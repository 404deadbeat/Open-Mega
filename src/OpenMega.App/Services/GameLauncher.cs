using OpenMega.App.Input;
using System.Diagnostics;
using System.Runtime.Versioning;
using Avalonia.Threading;
using OpenMega.Core.Emulation;
using OpenMega.Core.Models;
using OpenMega.Core.Services;
using OpenMega.Core.Systems;
using OpenMega.Hardware;

namespace OpenMega.App.Services;

/// <summary>The game that's running: what it is and how OpenMega controls it.</summary>
public sealed class GameSession
{
    public required string Title { get; init; }
    public required string SystemId { get; init; }
    public required string RomPath { get; init; }
    public required EmulatorConfig Emulator { get; init; }
    public long? GameId { get; init; }
    /// <summary>The emulator program; null when O-Mega's own player runs the game.</summary>
    public Process? Process { get; init; }
    /// <summary>O-Mega's own player (no separate program or window); null for other emulators.</summary>
    public OpenMega.Libretro.CorePlayer? Player { get; init; }
    public bool IsBuiltIn => Player != null;
    public bool HasExited => Player?.HasExited ?? Process?.HasExited ?? true;
    public DateTime Started { get; } = DateTime.Now;
    /// <summary>The emulator's window, once found.</summary>
    public nint Window { get; set; }
    /// <summary>RetroArch's command port; null for other emulators.</summary>
    public RetroArchCommands? Commands { get; init; }
    public bool IsRetroArch => Commands != null;
    /// <summary>The save-state slot RetroArch is on.</summary>
    public int Slot { get; set; } = 1;
    /// <summary>Folder where RetroArch writes save states.</summary>
    public string? StateFolder { get; init; }
    /// <summary>Cheats and patch it was started with (a restart uses them again).</summary>
    public LaunchExtras Extras { get; init; } = LaunchExtras.None;
    public bool Ending { get; set; }
    /// <summary>O-Mega's player: the picture filter in use (RetroArch games use a shader instead).</summary>
    public string Filter { get; set; } = "";
    /// <summary>O-Mega's player: the game's discs in the order the emulator holds them (the one started first).</summary>
    public IReadOnlyList<GameDisc> Discs { get; init; } = [];
}

/// <summary>Starts games in the user's emulators, shows them inside OpenMega and runs the in-game menu's actions.</summary>
public sealed class GameLauncher : IDisposable
{
    private const int RestartSlot = 9;
    private readonly EmulatorRegistry _emulators;
    private readonly ILibraryRepository _library;
    private readonly ISettingsStore _settings;
    private readonly string _dataRoot;
    private readonly RemixLink? _remix;
    private RetroArchRemote? _remote;
    private long _profileId;

    public GameLauncher(EmulatorRegistry emulators, ILibraryRepository library, ISettingsStore settings, string dataRoot, RemixLink? remix)
    {
        _emulators = emulators;
        _library = library;
        _settings = settings;
        _dataRoot = dataRoot;
        _remix = remix;
        if (remix != null && OperatingSystem.IsWindows())
        {
            remix.PadState += ForwardPad;
            // A controller plugged or unplugged, or the link turned off: let go of every Remix player,
            // so nothing is left held (a stuck stick would fight the PC's own controllers).
            remix.Changed += ReleaseRemixPlayers;
        }
    }

    /// <summary>
    /// Each player's own save folder under RetroArch's saves and states (null = the shared ones,
    /// which the first player keeps so existing saves stay theirs). Set by the main view model.
    /// </summary>
    public Func<long, string?>? SaveSubfolder { get; set; }

    public GameSession? Session { get; private set; }
    public bool IsPlaying => Session is { HasExited: false };

    /// <summary>
    /// Controllers for O-Mega's own player, in player order (set by the main view model). The flag: the left stick
    /// also works the d-pad (systems whose games mostly use the d-pad).
    /// </summary>
    public Func<bool, OpenMega.Libretro.PadState[]>? GamePads { get; set; }

    /// <summary>The O-Mega player a game is played as, given the one asked for (Player 1's controller may belong to someone else).</summary>
    public Func<long, long>? ChoosePlayer { get; set; }

    /// <summary>Systems whose games are played with the stick: there it's only the stick, never the d-pad too.</summary>
    public static bool StickOnly(string systemId) => systemId is "n64" or "gamecube" or "dreamcast" or "ps2";
    /// <summary>While the in-game menu is open, controllers drive the menu instead of the game.</summary>
    public bool MenuOpen { get; set; }

    /// <summary>A game started (UI thread). The game screen shows it.</summary>
    public event Action<GameSession>? Started;
    /// <summary>The game closed (UI thread): (title, how long it ran).</summary>
    public event Action<string, TimeSpan>? Ended;
    /// <summary>Why the last game stopped by itself (O-Mega's player couldn't run it), or null.</summary>
    public string? LastError { get; private set; }

    /// <summary>Starts <paramref name="romPath"/>. Returns null on success, or what went wrong.</summary>
    public string? Play(string romPath, string systemId, string title, long? gameId, long profileId, int? loadSlot = null, LaunchExtras? extras = null)
    {
        if (IsPlaying) return $"“{Session!.Title}” is still running.";
        if (!File.Exists(romPath)) return $"The game file is missing: {romPath}";
        if (ChoosePlayer is { } choose) profileId = choose(profileId);
        var emu = _emulators.For(systemId);
        if (emu is null)
            return $"No emulator is set up for {KnownSystems.Get(systemId).Name}. Add one in Settings → Emulators.";

        if (emu.IsBuiltIn) return PlayBuiltIn(emu, romPath, systemId, title, gameId, profileId, loadSlot, extras ?? LaunchExtras.None);

        string? extra = null;
        string? stateFolder = null;
        if (emu.IsRetroArch)
        {
            try { (extra, stateFolder) = RetroArchConfig(emu.Program, systemId, loadSlot, profileId); }
            catch (IOException) { /* fall back to RetroArch's own settings */ }
            if (extra != null) extra += ExtrasArguments(emu, romPath, extras ?? LaunchExtras.None);
            // The emulator's own options for this system (resolution; N64 drawn 4:3).
            if (CoreOptions.CoreFor(systemId) is { } core && emu.Arguments.Contains(core.CoreDll, StringComparison.OrdinalIgnoreCase))
                try
                {
                    var opt = Path.Combine(Path.GetDirectoryName(emu.Program)!, "config", core.OptionsName, core.OptionsName + ".opt");
                    var values = CoreOptions.For(systemId, DisplayOptions.Load(_settings, systemId));
                    // A real Saturn BIOS (the user's own) is used when it's there.
                    if (values.ContainsKey("yabasanshiro_force_hle_bios")
                        && File.Exists(Path.Combine(SystemFolder(), "saturn_bios.bin")))
                        values["yabasanshiro_force_hle_bios"] = "disabled";
                    CoreOptions.Write(opt, values);
                }
                catch (IOException) { }
            // The BIOS the player made active (a region), or automatic.
            var activeBios = _settings.Get(ISettingsStore.GlobalScope, BiosChoice.KeyPrefix + systemId);
            if (BiosChoice.OptionFor(systemId, activeBios) is { } region && emu.Arguments.Contains(region.CoreDll, StringComparison.OrdinalIgnoreCase))
                try
                {
                    var opt = Path.Combine(Path.GetDirectoryName(emu.Program)!, "config", region.OptionsName, region.OptionsName + ".opt");
                    CoreOptions.Write(opt, new Dictionary<string, string> { [region.Key] = region.Value });
                }
                catch (IOException) { }
        }

        Process process;
        try
        {
            var info = EmulatorLaunch.StartInfo(emu, romPath, systemId, extra);
            process = Process.Start(info) ?? throw new InvalidOperationException("It didn't start.");
        }
        catch (Exception ex)
        {
            return $"Couldn't start {emu.Name}: {ex.Message}";
        }

        _profileId = profileId;
        var session = new GameSession
        {
            Title = title, SystemId = systemId, RomPath = romPath, Emulator = emu, GameId = gameId, Process = process,
            Commands = extra != null ? new RetroArchCommands() : null,
            StateFolder = stateFolder,
            Extras = extras ?? LaunchExtras.None,
            Slot = loadSlot ?? 1,
        };
        Session = session;
        if (emu.IsRetroArch) _remote ??= new RetroArchRemote();

        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => Dispatcher.UIThread.Post(() => OnExited(session));
        Started?.Invoke(session);
        if (session.Commands != null) _ = Task.Run(() => AfterStart(session, loadSlot));
        return null;
    }

    /// <summary>
    /// O-Mega's own player: the core runs inside O-Mega (no RetroArch). It uses RetroArch's system folder
    /// (BIOS files) and the same battery save file RetroArch would, so a game keeps its progress either way.
    /// </summary>
    private string? PlayBuiltIn(EmulatorConfig emu, string romPath, string systemId, string title, long? gameId, long profileId,
        int? loadSlot, LaunchExtras extras)
    {
        var saveFile = SaveFileFor(systemId, romPath, profileId)
                       ?? Path.Combine(OwnFolder("Saves", profileId), Path.GetFileNameWithoutExtension(romPath) + ".srm");
        var system = SystemFolder();
        Directory.CreateDirectory(system);
        // BIOS files dropped into the BIOS folder since O-Mega started count straight away.
        try { if (system == PlayerFiles.System(_dataRoot)) BiosFiles.Sync(_dataRoot); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (MissingBios(systemId, system, romPath) is { } missingBios)
            return BiosFiles.FolderFor(_dataRoot, systemId) is { } drop
                ? $"{OpenMega.Core.Systems.KnownSystems.Get(systemId).Name} games need your own BIOS. Put it in O-Mega's BIOS folder: {drop}"
                  + (systemId == "ps2" ? "" : $" ({string.Join(" or ", OpenMega.Core.Systems.SystemInfo.BiosFor(systemId)!.Files.Select(f => Path.GetFileName(f.File)))})")
                : missingBios;

        // The core's own settings: the system's display choices and the BIOS region the player picked.
        var coreName = Path.GetFileNameWithoutExtension(emu.Program).Replace("_libretro", "", StringComparison.OrdinalIgnoreCase);
        var options = new Dictionary<string, string>();
        if (CoreOptions.CoreFor(systemId) is { } c && c.CoreDll.Equals(coreName, StringComparison.OrdinalIgnoreCase))
            foreach (var (k, v) in CoreOptions.For(systemId, DisplayOptions.Load(_settings, systemId))) options[k] = v;
        if (BiosChoice.OptionFor(systemId, _settings.Get(ISettingsStore.GlobalScope, BiosChoice.KeyPrefix + systemId)) is { } region
            && region.CoreDll.Equals(coreName, StringComparison.OrdinalIgnoreCase))
            options[region.Key] = region.Value;

        // Save states sit with RetroArch's, under the same names, so either can load them.
        var states = RetroArchFolder("savestate_directory", ":\\states", profileId)
                     ?? OwnFolder("States", profileId);
        var startState = loadSlot is { } ls
            ? Path.Combine(states, Path.GetFileNameWithoutExtension(romPath) + (ls == 0 ? ".state" : $".state{ls}")) : null;
        List<string> cheats = [];
        if (extras.CheatSource is { } source && extras.Cheats.Count > 0)
            try { cheats = CheatFiles.Read(source).Where(c => extras.Cheats.Contains(c.Index)).Select(c => c.Code).ToList(); }
            catch (IOException) { }

        // A game on several discs: the one picked starts; the others go in the emulator's disc list.
        var discs = DiscSet.IsDiscImage(romPath) ? DiscSet.For(romPath) : [new GameDisc(1, romPath)];
        discs = [.. discs.Where(d => d.Path == romPath), .. discs.Where(d => d.Path != romPath)];

        var player = new OpenMega.Libretro.CorePlayer(emu.Program, romPath, system, Path.GetDirectoryName(saveFile)!, saveFile, options)
        {
            Patch = extras.Patch,
            OtherDiscs = discs.Skip(1).Select(d => d.Path).ToList(),
            Cheats = cheats,
            LoadStateAtStart = startState,
            Pads = () => MenuOpen ? [] : GamePads?.Invoke(!StickOnly(systemId)) ?? [],
            Rumble = GamepadInput.SetRumble,
            Unpack7z = (archive, extensions) => Unpacked.Get(archive, extensions, _dataRoot),
            Mute = Environment.GetEnvironmentVariable("OPENMEGA_MUTE") == "1",
        };
        _profileId = profileId;
        var session = new GameSession
        {
            Title = title, SystemId = systemId, RomPath = romPath, Emulator = emu, GameId = gameId, Player = player,
            StateFolder = states, Extras = extras, Discs = discs, Filter = DisplayOptions.Load(_settings, systemId).Filter,
        };
        Session = session;
        player.Exited += () => Dispatcher.UIThread.Post(() => OnExited(session));
        // A restart's spare slot is only for that restart.
        if (startState != null && loadSlot == RestartSlot)
            player.Ready += () => { TryDelete(startState); TryDelete(startState + ".png"); };
        try { player.Start(); }
        catch (Exception ex)
        {
            Session = null;
            return $"Couldn't start {emu.Name}: {ex.Message}";
        }
        Started?.Invoke(session);
        return null;
    }

    /// <summary>Once RetroArch runs the game: put the saved filter on, and continue from a restart if asked.</summary>
    private void AfterStart(GameSession s, int? loadSlot)
    {
        if (s.Commands is not { } cmd || !cmd.WaitUntilRunning(20000)) return;
        Thread.Sleep(300);
        // Newer RetroArch starts on its own slot whatever the settings say: step to the bottom
        // ("auto", below 0) and up once, so OpenMega knows it's on slot 0.
        for (var i = 0; i < 12; i++) { cmd.Send("STATE_SLOT_MINUS"); Thread.Sleep(20); }
        cmd.Send("STATE_SLOT_PLUS");
        s.Slot = 0;
        Thread.Sleep(100);
        var options = DisplayOptions.Load(_settings, s.SystemId);
        if (options.Filter.Length > 0) ApplyFilter(s, options.Filter);
        if (loadSlot is { } slot)
        {
            cmd.Send($"LOAD_STATE_SLOT {slot}");
            Thread.Sleep(300);
            TryDelete(StatePath(s, slot));
            TryDelete(StatePath(s, slot) + ".png");
        }
    }

    private void OnExited(GameSession s)
    {
        if (Session != s) return;
        var played = DateTime.Now - s.Started;
        LastError = s.Player?.Error is { } error ? $"{s.Title} didn't run: {error}" : null;
        if (s.GameId is { } id) _library.RecordPlay(_profileId, id, played);
        s.Commands?.Dispose();
        Session = null;
        MenuOpen = false;
        _virtual?.Disconnect();
        if (!s.Ending) Ended?.Invoke(s.Title, played);
    }

    /// <summary>
    /// Cheats: writes the cheat file RetroArch loads for this game (or takes O-Mega's away when none are on).
    /// Patch: RetroArch applies it as the game loads (the game file itself is never changed); "none" also
    /// stops RetroArch picking up a patch file that happens to sit next to the game.
    /// </summary>
    private static string ExtrasArguments(EmulatorConfig emu, string romPath, LaunchExtras x)
    {
        var raDir = Path.GetDirectoryName(emu.Program)!;
        if (System.Text.RegularExpressions.Regex.Match(emu.Arguments, @"-L\s+""?([^""]+?\.dll)") is { Success: true } m
            && CheatFiles.CoreName(raDir, m.Groups[1].Value) is { } core)
        {
            var target = Path.Combine(raDir, "cheats", core, Path.GetFileNameWithoutExtension(romPath) + ".cht");
            try
            {
                if (x.CheatSource is { } src && x.Cheats.Count > 0) CheatFiles.Apply(src, target, x.Cheats);
                else CheatFiles.Apply("", target, []);
            }
            catch (IOException) { }
        }
        return x.Patch is { } p && File.Exists(p)
            ? $" --{Path.GetExtension(p).TrimStart('.').ToLowerInvariant()} \"{p}\""
            : " --no-patch";
    }

    /// <summary>
    /// A game list for <see cref="OpenMega.Core.Artwork.GameDatabase"/>: Open-Mega's own, built into the app ("Nintendo - Nintendo 64.rdb"),
    /// or else RetroArch's database file (database\rdb\<paramref name="file"/>) when this PC has one; null when neither.
    /// </summary>
    public string? RetroArchDatabase(string file) => OpenMega.Core.Artwork.GameDatabase.HasList(file) ? file : _emulators.Load()
        .Where(e => e.IsRetroArch)
        .Select(e => Path.Combine(Path.GetDirectoryName(e.Program) ?? "", "database", "rdb", file))
        .FirstOrDefault(File.Exists);

    /// <summary>Where RetroArch keeps this player's save for a game file (saves\\[player]\\name.srm), or null.</summary>
    public string? SaveFileFor(string systemId, string romPath, long profileId)
    {
        // O-Mega's own player uses RetroArch's save files too, so both keep the same progress.
        var emu = _emulators.For(systemId) is { IsRetroArch: true } own ? own
            : _emulators.Load().FirstOrDefault(e => e.IsRetroArch && File.Exists(e.Program));
        if (emu is null) return null;
        var raDir = Path.GetDirectoryName(emu.Program)!;
        var dir = ReadSetting(Path.Combine(raDir, "retroarch.cfg"), "savefile_directory") ?? ":\\saves";
        if (dir.StartsWith(':')) dir = Path.Combine(raDir, dir.TrimStart(':', '\\', '/'));
        if (SaveSubfolder?.Invoke(profileId) is { } sub) dir = Path.Combine(dir, sub);
        return Path.Combine(dir, Path.GetFileNameWithoutExtension(romPath) + ".srm");
    }

    /// <summary>O-Mega's own folder for saves or states when there's no RetroArch (with this player's own subfolder).</summary>
    private string OwnFolder(string name, long profileId) =>
        SaveSubfolder?.Invoke(profileId) is { } sub ? Path.Combine(_dataRoot, name, sub) : Path.Combine(_dataRoot, name);

    /// <summary>A folder from RetroArch's settings (with this player's own subfolder), or null without RetroArch.</summary>
    private string? RetroArchFolder(string key, string fallback, long? profileId)
    {
        if (_emulators.Load().FirstOrDefault(e => e.IsRetroArch && File.Exists(e.Program)) is not { } emu) return null;
        var raDir = Path.GetDirectoryName(emu.Program)!;
        var dir = ReadSetting(Path.Combine(raDir, "retroarch.cfg"), key) ?? fallback;
        if (dir.StartsWith(':')) dir = Path.Combine(raDir, dir.TrimStart(':', '\\', '/'));
        if (profileId is { } id && SaveSubfolder?.Invoke(id) is { } sub) dir = Path.Combine(dir, sub);
        return dir;
    }

    /// <summary>
    /// The BIOS folder: O-Mega's own (Data\Emulators\System, also given to RetroArch when O-Mega starts it) once it
    /// exists, otherwise RetroArch's.
    /// </summary>
    public string SystemFolder()
    {
        var own = PlayerFiles.System(_dataRoot);
        return Directory.Exists(own) ? own : RetroArchSystemFolder() ?? own;
    }

    /// <summary>RetroArch's system folder (where BIOS files go), from its own settings; null without RetroArch.</summary>
    public string? RetroArchSystemFolder()
    {
        if (_emulators.Load().FirstOrDefault(e => e.IsRetroArch) is not { } emu) return null;
        var raDir = Path.GetDirectoryName(emu.Program)!;
        var dir = ReadSetting(Path.Combine(raDir, "retroarch.cfg"), "system_directory") ?? ":\\system";
        return dir.StartsWith(':') ? Path.Combine(raDir, dir.TrimStart(':', '\\', '/')) : dir;
    }

    /// <summary>Null when the Saturn emulator has the BIOS it needs; otherwise what to tell the player.</summary>
    /// <summary>
    /// For O-Mega's player: null when the system has the BIOS its emulator needs (or needs none), otherwise what to
    /// tell the player. Neo Geo's BIOS set may also sit beside the game, as arcade sets often do.
    /// </summary>
    public static string? MissingBios(string systemId, string folder, string? romPath = null)
    {
        if (systemId == "ps2")
        {
            var ps2 = Path.Combine(folder, "pcsx2", "bios");
            return Directory.Exists(ps2) && Directory.EnumerateFiles(ps2).Any() ? null
                : $"PS2 games need your own PS2 BIOS. Put it in {ps2}.";
        }
        if (OpenMega.Core.Systems.SystemInfo.BiosFor(systemId) is not { Required: true } bios) return null;
        var beside = romPath is null ? null : Path.GetDirectoryName(romPath);
        if (bios.Files.Any(f => File.Exists(Path.Combine(folder, f.File)) || (systemId == "neogeo" && beside != null && File.Exists(Path.Combine(beside, f.File)))))
            return null;
        return $"{OpenMega.Core.Systems.KnownSystems.Get(systemId).Name} games need your own BIOS "
               + $"({string.Join(" or ", bios.Files.Select(f => f.File))}). Put it in {folder}.";
    }

    public string? MissingSaturnBios()
    {
        var emu = _emulators.Load().FirstOrDefault(e => e.Systems.Contains("saturn"));
        if (emu is not { IsRetroArch: true }) return null;
        var system = SystemFolder();
        string[] files = emu.Arguments.Contains("mednafen_saturn", StringComparison.OrdinalIgnoreCase) ? ["sega_101.bin", "mpr-17933.bin"]
            : emu.Arguments.Contains("yabasanshiro", StringComparison.OrdinalIgnoreCase) ? ["saturn_bios.bin"]
            : [];
        if (files.Length == 0 || files.Any(f => File.Exists(Path.Combine(system, f)))) return null;
        return $"Saturn games need your Saturn BIOS. Put your own {string.Join(" or ", files)} in {system}.";
    }

    // ───────────── in-game menu actions ─────────────

    public void Pause()
    {
        if (Session?.Player is { } p) p.Pause();
        else if (Session?.Commands is { } c) Task.Run(c.Pause);
    }

    public void Resume()
    {
        if (Session?.Player is { } p) p.Resume();
        else if (Session?.Commands is { } c) Task.Run(c.Resume);
    }

    /// <summary>Save-state file for a slot (slot 0 has no number), and its screenshot (+ ".png").</summary>
    public static string StatePath(GameSession s, int slot) =>
        Path.Combine(s.StateFolder ?? "", Path.GetFileNameWithoutExtension(s.RomPath) + (slot == 0 ? ".state" : $".state{slot}"));

    /// <summary>RetroArch only steps the slot up or down, so step from where it is.</summary>
    private static void SelectSlot(GameSession s, int slot)
    {
        if (s.Commands is not { } cmd) return;
        while (s.Slot < slot) { cmd.Send("STATE_SLOT_PLUS"); s.Slot++; Thread.Sleep(30); }
        while (s.Slot > slot) { cmd.Send("STATE_SLOT_MINUS"); s.Slot--; Thread.Sleep(30); }
    }

    /// <summary>Saves to a slot and waits until the file is written.</summary>
    public async Task<bool> SaveState(int slot)
    {
        if (Session is { Player: { } player } ps) return await player.SaveState(StatePath(ps, slot));
        if (Session is not { Commands: { } cmd } s) return false;
        var path = StatePath(s, slot);
        var before = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        await Task.Run(() =>
        {
            SelectSlot(s, slot); // there's no "save to slot n" command, only steps
            cmd.Send("SAVE_STATE");
        });
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(100);
            if (File.Exists(path) && File.GetLastWriteTimeUtc(path) > before) { await Task.Delay(200); return true; }
        }
        return false;
    }

    public async Task LoadState(int slot)
    {
        if (Session is { Player: { } player } ps) { await player.LoadState(StatePath(ps, slot)); return; }
        if (Session is not { Commands: { } cmd } s) return;
        await Task.Run(() =>
        {
            cmd.Send($"LOAD_STATE_SLOT {slot}");
            // Give it time to load before the menu closes and un-pauses.
            Thread.Sleep(300);
            for (var i = 0; i < 20 && cmd.Status() is null; i++) Thread.Sleep(150);
        });
    }

    /// <summary>Changes the disc in O-Mega's player (index in <see cref="GameSession.Discs"/>).</summary>
    public async Task<bool> ChangeDisc(int index) => Session?.Player is { } p && await p.ChangeDisc(index);

    /// <summary>Puts a filter on now and remembers it for this system.</summary>
    public bool SetFilter(string filterId)
    {
        if (Session is not { } s) return false;
        var options = DisplayOptions.Load(_settings, s.SystemId);
        options.Filter = filterId;
        options.Save(_settings, s.SystemId);
        return ApplyFilter(s, filterId);
    }

    private bool ApplyFilter(GameSession s, string filterId)
    {
        if (s.IsBuiltIn)
        {
            if (!Controls.CoreScreen.Filters.Contains(filterId)) return false;
            s.Filter = filterId;
            return true;
        }
        if (s.Commands is not { } cmd || DisplayOptions.Filters.FirstOrDefault(f => f.Id == filterId) is not { } filter) return false;
        var driver = ReadSetting(Path.Combine(Path.GetDirectoryName(s.Emulator.Program)!, "retroarch.cfg"), "video_driver") ?? "gl";
        if (DisplayOptions.PresetPath(s.Emulator.Program, driver, filter) is not { } preset) return false;
        cmd.Send("SET_SHADER " + preset);
        return true;
    }

    public void Screenshot()
    {
        if (Session is not { } s) return;
        if (s.Player is { } player)
        {
            var folder = RetroArchFolder("screenshot_directory", ":\\screenshots", null) ?? Path.Combine(_dataRoot, "Screenshots");
            _ = player.Screenshot(Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(s.RomPath)}-{DateTime.Now:yyMMdd-HHmmss}.png"));
        }
        else s.Commands?.Send("SCREENSHOT");
    }
    /// <summary>
    /// Starts the game over. Newer RetroArch takes a RESET command; older ones (1.9.x) ignore
    /// commands, so then the game is closed (writing its save) and started again.
    /// </summary>
    public async Task<string?> Reset()
    {
        if (Session is not { } s) return null;
        if (s.Player is { } player) { await player.Reset(); return null; }
        if (s.Commands is { } cmd && await Task.Run(() => cmd.Status() != null))
        {
            cmd.Send("RESET");
            return null;
        }
        s.Ending = true;
        await Exit();
        for (var i = 0; i < 50 && Session == s; i++) await Task.Delay(100);
        return Play(s.RomPath, s.SystemId, s.Title, s.GameId, _profileId);
    }

    /// <summary>
    /// Closes the game the way the emulator expects, so its save files are written:
    /// RetroArch's QUIT command where it listens, and closing its window (like its close button),
    /// which works on every version. If it still runs after that, it is stopped.
    /// </summary>
    public async Task Exit()
    {
        if (Session is not { } s || s.HasExited) return;
        if (s.Player is { } player)
        {
            // Stops between frames and writes the battery save; OnExited follows from the player.
            await Task.Run(() => player.Stop());
            return;
        }
        if (s.Process is null) return;
        s.Commands?.Send("QUIT");
        await Task.Delay(250);
        if (!s.Process.HasExited) CloseWindow(s);
        for (var i = 0; i < 60 && !s.Process.HasExited; i++) await Task.Delay(100);
        if (!s.Process.HasExited)
            try { s.Process.Kill(); } catch (InvalidOperationException) { }
    }

    /// <summary>The game's window lives inside OpenMega's, so it is closed by its own handle.</summary>
    private static void CloseWindow(GameSession s)
    {
        if (s.Process is null) return;
        if (!NativeWindows.Close(s.Window) && !NativeWindows.Close(NativeWindows.FindProcessWindow(s.Process.Id)))
            s.Process.CloseMainWindow();
    }

    /// <summary>
    /// Restarts the game so new display settings take effect, continuing where it was:
    /// saves to a spare slot, closes, starts again and loads that slot.
    /// </summary>
    public async Task<string?> RestartKeepingPlace()
    {
        if (Session is not { } s || (s.Commands is null && !s.IsBuiltIn)) return "This game can't restart in place.";
        var saved = await SaveState(RestartSlot);
        s.Ending = true;
        await Exit();
        for (var i = 0; i < 50 && Session == s; i++) await Task.Delay(100);
        return Play(s.RomPath, s.SystemId, s.Title, s.GameId, _profileId, saved ? RestartSlot : null, s.Extras);
    }

    // ───────────── RetroArch settings copy ─────────────

    /// <summary>
    /// RetroArch reads its settings from a copy, so the user's own retroarch.cfg is never changed.
    /// The copy hides RetroArch's own window parts and menu (OpenMega shows the game and its menu),
    /// turns on the controls OpenMega uses, and lowers input delay.
    /// </summary>
    private (string Arguments, string StateFolder) RetroArchConfig(string retroarchExe, string systemId, int? loadSlot, long profileId)
    {
        var raDir = Path.GetDirectoryName(retroarchExe)!;
        var source = Path.Combine(raDir, "retroarch.cfg");
        var folder = Path.Combine(_dataRoot, "Emulators");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, "retroarch-openmega.cfg");

        var o = new Dictionary<string, string>
        {
            // Module Loader controllers and the in-game menu's commands.
            ["network_remote_enable"] = "true",
            ["network_remote_base_port"] = RetroArchRemote.BasePort.ToString(),
            ["network_cmd_enable"] = "true",
            ["network_cmd_port"] = RetroArchCommands.DefaultPort.ToString(),
            // Shown inside OpenMega: a plain window, started off-screen until OpenMega takes it in.
            ["video_fullscreen"] = "false",
            ["video_window_show_decorations"] = "false",
            ["ui_menubar_enable"] = "false",
            ["ui_companion_start_on_boot"] = "false",
            ["video_window_save_positions"] = "true",
            ["video_windowed_position_x"] = "-4000",
            ["video_windowed_position_y"] = "-4000",
            ["pause_nonactive"] = "false",
            // OpenMega's menu replaces RetroArch's: no menu or quit shortcuts, no RetroArch pop-ups.
            ["input_menu_toggle"] = "nul",
            ["input_menu_toggle_btn"] = "nul",
            ["input_menu_toggle_gamepad_combo"] = "0",
            ["input_exit_emulator"] = "nul",
            ["input_exit_emulator_btn"] = "nul",
            ["quit_press_twice"] = "false",
            ["menu_enable_widgets"] = "false",
            ["video_font_enable"] = "false",
            // No on-screen touch controller (newer RetroArch shows one by default).
            ["input_overlay_enable"] = "false",
            ["input_overlay_enable_autopreferred"] = "false",
            ["input_overlay_show_mouse_cursor"] = "false",
            // Less input delay: no frames queued up ahead of the screen.
            ["video_hard_sync"] = "true",
            ["video_hard_sync_frames"] = "0",
            ["video_max_swapchain_images"] = "2",
            // Save states with a screenshot each, starting on slot 1.
            ["savestate_thumbnail_enable"] = "true",
            // O-Mega's BIOS folder, shared with its own player (one set of BIOS files and memory cards).
            ["system_directory"] = SystemFolder(),
            ["state_slot"] = (loadSlot ?? 1).ToString(),
            // Cheats chosen on the Start screen: RetroArch loads cheats\<core>\<game>.cht by itself.
            ["apply_cheats_after_load"] = "true",
        };
        // Module Loader controllers come in through RetroArch's network remote, one player each. Only the
        // players that have one listen to it; the rest are left to the PC's own controllers.
        _remixPlayers = _remix is { IsOpen: true } ? Math.Min(4, _remix.ConnectedPorts.Count) : 0;
        o["network_remote_enable"] = _remixPlayers > 0 ? "true" : "false";
        for (var p = 1; p <= 4; p++) o[$"network_remote_enable_user_p{p}"] = p <= _remixPlayers ? "true" : "false";
        // With ViGEmBus installed and a Remix module that has controller ports: the game reads only O-Mega's
        // virtual Xbox 360 controllers (RetroArch reads them every frame). Remix pads take players 1, 2…, the
        // PC's own controllers are copied into the ones after, so they move up to player 1 when every Remix
        // pad is unplugged, and a Remix pad plugged in mid-game takes its place again.
        _usingVirtual = false;
        var modulePorts = _remix is { IsOpen: true } ? RemixLink.DescribeModule(_remix.ModuleType).SystemId switch
        {
            "snes" => 2,
            "n64" => 4,
            _ => 0,
        } : 0;
        if (modulePorts > 0 && VirtualPadsWanted && VirtualPadsDriver() is { } pads)
        {
            var pcPads = VirtualPads.ConnectedSlots();
            var count = Math.Min(4 - pcPads.Count, modulePorts + pcPads.Count); // XInput has 4 slots in all
            var slots = count > 0 ? pads.Connect(count) : [];
            if (slots.Count > 0 && slots.All(s => s >= 0))
            {
                _usingVirtual = true;
                _remixPlayers = count;
                o["network_remote_enable"] = "false";
                for (var p = 1; p <= 4; p++) o[$"network_remote_enable_user_p{p}"] = "false";
                o["input_joypad_driver"] = "xinput";
                // Players past ours: no controller (the PC's own reach the game through ours).
                for (var p = 1; p <= 4; p++)
                    o[$"input_player{p}_joypad_index"] = (p <= slots.Count ? slots[p - 1] : 15).ToString();
                pads.StartRouting(() => _remix?.ConnectedPorts.Count ?? 0, () => MenuOpen || !IsPlaying);
                RemixLink.Log($"Game controllers: {count} virtual Xbox 360 (XInput {string.Join(", ", slots)}); "
                              + $"{_remix!.ConnectedPorts.Count} Module Loader pad(s) first, then PC controller(s) at XInput {string.Join(", ", pcPads)}");
            }
            else pads.Disconnect();
        }
        if (!_usingVirtual && _remixPlayers > 0)
            RemixLink.Log($"Game controllers: RetroArch network remote for {_remixPlayers} Remix player(s)"
                          + (VirtualPadsWanted ? " (ViGEmBus not installed)" : ""));
        foreach (var kv in DisplayOptions.Load(_settings, systemId).RetroArchSettings()) o[kv.Key] = kv.Value;
        // Run-ahead (from the user's own retroarch.cfg) needs save states these cores can't make reliably.
        // N64: RetroArch crashes about two seconds into every game. GameCube (Dolphin): with cheats applied
        // after loading as well, Dolphin crashes as the disc boots.
        if (systemId is "n64" or "gamecube") o["run_ahead_enabled"] = "false";
        // Hard GPU sync (also from the user's retroarch.cfg) waits for the graphics card every frame: cheap for
        // light systems, but it slows GameCube games down.
        if (systemId == "gamecube") o["video_hard_sync"] = "false";

        var lines = File.Exists(source) ? File.ReadAllLines(source).ToList() : [];
        var stateDir = ReadSetting(lines, "savestate_directory") ?? ":\\states";
        if (SaveSubfolder?.Invoke(profileId) is { } sub)
        {
            // This player's own saves and save states.
            string Resolve(string d) => d.StartsWith(':') ? Path.Combine(raDir, d.TrimStart(':', '\\', '/')) : d;
            var saves = Path.Combine(Resolve(ReadSetting(lines, "savefile_directory") ?? ":\\saves"), sub);
            var ownStates = Path.Combine(Resolve(stateDir), sub);
            Directory.CreateDirectory(saves);
            Directory.CreateDirectory(ownStates);
            o["savefile_directory"] = saves;
            o["savestate_directory"] = ownStates;
            stateDir = ownStates;
        }
        for (var i = 0; i < lines.Count; i++)
        {
            var key = lines[i].Split('=', 2)[0].Trim();
            if (o.Remove(key, out var value)) lines[i] = $"{key} = \"{value}\"";
        }
        lines.AddRange(o.Select(kv => $"{kv.Key} = \"{kv.Value}\""));
        File.WriteAllLines(target, lines);

        // ":" at the start of a RetroArch path means RetroArch's own folder.
        var states = stateDir.StartsWith(':') ? Path.Combine(raDir, stateDir.TrimStart(':', '\\', '/')) : stateDir;
        // For tracking down problems: OPENMEGA_RALOG=path writes RetroArch's own log there.
        if (Environment.GetEnvironmentVariable("OPENMEGA_RALOG") is { Length: > 0 } raLog)
            return ($"--config \"{target}\" --verbose --log-file \"{raLog}\"", states);
        return ($"--config \"{target}\"", states);
    }

    private static string? ReadSetting(string cfg, string key) =>
        File.Exists(cfg) ? ReadSetting(File.ReadAllLines(cfg), key) : null;

    private static string? ReadSetting(IEnumerable<string> lines, string key) =>
        lines.Select(l => l.Split('=', 2)).Where(p => p.Length == 2 && p[0].Trim() == key)
            .Select(p => p[1].Trim().Trim('"')).FirstOrDefault();

    private static void TryDelete(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    // ───────────── Module Loader controllers → RetroArch ─────────────

    /// <summary>How many players the running game takes from the Remix (set when it starts).</summary>
    private int _remixPlayers;

    private void ReleaseRemixPlayers()
    {
        _virtual?.ReleaseAll();
        if (_remote is null) return;
        for (var p = 0; p < 4; p++) _remote.Clear(p);
        // Again a moment later, in case a reading was on its way or a packet was lost.
        _ = Task.Delay(300).ContinueWith(_ => { if (_remote is { } r) for (var p = 0; p < 4; p++) r.Clear(p); });
    }

    /// <summary>Remix module controller → RetroPad, laid out like an N64 controller in RetroArch's N64 cores.</summary>
    [SupportedOSPlatform("windows")]
    private void ForwardPad(RemixPadState s)
    {
        if (_remote is null || !IsPlaying || _remix is null) return;
        var player = _remix.ConnectedPorts.ToList().IndexOf(s.Port);
        // A reading for a port with nothing in it (just unplugged) belongs to no player.
        if (player < 0 || player >= _remixPlayers) return;
        if (MenuOpen) { SendPad(player, 0, [0, 0, 0, 0]); return; }
        // SNES pad (EM02): RetroArch's RetroPad numbers its buttons in the SNES pad's own order.
        // (The Polymega button opens O-Mega's game menu, so the game never sees it.)
        if (s.IsSnes) { SendPad(player, (ushort)(s.Snes & ~SnesButtons.Polymega), [0, 0, 0, 0]); return; }

        ushort b = 0;
        void Set(bool on, int id) { if (on) b |= (ushort)(1 << id); }
        Set(s.A, RetroArchRemote.B);       // N64 A → RetroPad B (bottom face button)
        Set(s.B, RetroArchRemote.Y);       // N64 B → RetroPad Y (left face button)
        Set(s.Z, RetroArchRemote.L2);
        Set(s.L, RetroArchRemote.L);
        Set(s.R, RetroArchRemote.R);
        Set(s.Start, RetroArchRemote.Start);
        Set(s.DUp, RetroArchRemote.Up);
        Set(s.DDown, RetroArchRemote.Down);
        Set(s.DLeft, RetroArchRemote.Left);
        Set(s.DRight, RetroArchRemote.Right);

        // N64 stick ≈ ±80 (up = positive). RetroPad: ±32767, down = positive.
        static short Axis(int v) => (short)Math.Clamp(v * 410, -32767, 32767);
        // C buttons sit on the right stick in RetroArch's N64 cores.
        short cx = (short)((s.CRight ? 32767 : 0) - (s.CLeft ? 32767 : 0));
        short cy = (short)((s.CDown ? 32767 : 0) - (s.CUp ? 32767 : 0));
        SendPad(player, b, [Axis(s.StickX), Axis(-s.StickY), cx, cy]);
    }

    /// <summary>A Remix player's controller to the game: the virtual controller if there is one, else RetroArch's network remote.</summary>
    private void SendPad(int player, ushort retroPad, ReadOnlySpan<short> axes)
    {
        if (_usingVirtual && _virtual is { } v) v.Set(player, retroPad, axes);
        else _remote?.Update(player, retroPad, axes);
    }

    // ───────────── virtual controllers (ViGEmBus) ─────────────

    /// <summary>Global setting: "network" = always RetroArch's network remote; anything else = virtual controllers when ViGEmBus is installed.</summary>
    public const string PadMethodKey = "input.remixPadMethod";

    private VirtualPads? _virtual;
    private bool _virtualTried;
    private volatile bool _usingVirtual;

    public bool VirtualPadsWanted => _settings.Get(ISettingsStore.GlobalScope, PadMethodKey) != "network";

    /// <summary>The ViGEmBus connection, or null when the driver isn't installed (checked once).</summary>
    public VirtualPads? VirtualPadsDriver()
    {
        if (!_virtualTried) { _virtualTried = true; _virtual = VirtualPads.TryCreate(); }
        return _virtual;
    }

    /// <summary>The driver was just installed: look for it again at the next game (not while one is running).</summary>
    public void RecheckVirtualPads()
    {
        if (IsPlaying || _virtual != null) return;
        _virtualTried = false;
    }

    /// <summary>Whether the running game gets Module Loader controllers as virtual controllers.</summary>
    public bool UsingVirtualPads => _usingVirtual && IsPlaying;

    /// <summary>The XInput slots the virtual controllers hold (O-Mega's own menus ignore them: the Remix pads already count).</summary>
    public IReadOnlyList<int> VirtualSlots => _virtual?.Slots ?? [];

    /// <summary>OpenMega is closing: close the game it started too (its window lives inside OpenMega's).</summary>
    public void Dispose()
    {
        if (Session is { Player: { } player } built)
        {
            built.Ending = true;
            player.Stop(); // writes the battery save
        }
        else if (Session is { Process: { } process } s && !process.HasExited)
        {
            s.Ending = true;
            s.Commands?.Send("QUIT");
            CloseWindow(s);
            if (!process.WaitForExit(5000))
                try { process.Kill(); } catch (InvalidOperationException) { }
        }
        _remote?.Dispose();
        _virtual?.Dispose();
    }
}
