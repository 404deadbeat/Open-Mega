using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenMega.App.Input;
using OpenMega.App.Services;
using OpenMega.Core.Hardware;
using OpenMega.Core.Models;
using OpenMega.Core.Services;
using OpenMega.Hardware;

namespace OpenMega.App.ViewModels;

public interface IInputHandler
{
    void HandleInput(InputAction action);
}

public partial class MainViewModel : ViewModelBase
{
    public DashboardViewModel Dashboard { get; }
    public HardwareCenterViewModel Hardware { get; } = new();
    public LibraryViewModel Library { get; }
    public SettingsViewModel Settings { get; }
    public ControlsViewModel Controls { get; }
    public KeyBindings Keys { get; }
    public GamepadInput Gamepad { get; }
    /// <summary>Controllers currently plugged into the Remix's Element Module.</summary>
    public Func<int> RemixPadCount { get; } = () => 0;
    /// <summary>The Remix's controllers as player games see them (null without a Remix).</summary>
    private Func<bool, List<(int Port, OpenMega.Libretro.PadState Pad)>>? RemixGamePads { get; }
    /// <summary>The Remix's controllers as last read (empty without a Remix).</summary>
    private Func<List<OpenMega.Hardware.RemixPadState>> RemixPadList { get; } = () => [];
    public ControllerProfiles PadProfiles { get; }
    public ControllersViewModel Controllers { get; }
    public ControllerSetupViewModel ControllerSetup { get; }
    /// <summary>The player a game just started as, when Player 1's controller chose them.</summary>
    private string? PlayingAs { get; set; }

    public EmulatorsViewModel Emulators { get; }
    public ProfilesViewModel? Profiles { get; }
    public GameLauncher Launcher { get; }
    /// <summary>The cartridge screen (Windows, with the Remix extension).</summary>
    public ViewModelBase? Cartridge { get; }

    /// <summary>The game screen (Windows): the emulator's picture inside OpenMega.</summary>
    public ViewModelBase? Game { get; }
    /// <summary>The Right + Start menu over a running game.</summary>
    public GameMenuViewModel GameMenu { get; }
    public bool GameMenuVisible { get; private set; }
    /// <summary>The window shows (true) or hides (false) the in-game menu.</summary>
    public event Action<bool>? GameMenuShown;
    private ViewModelBase? _pageBeforeGame;

    /// <summary>A game closed: the window should come back to the front.</summary>
    public event Action? WindowRestoreRequested;

    /// <summary>The window applies full-screen changes made on the Settings screen.</summary>
    public event Action<bool>? FullscreenChanged;

    [ObservableProperty]
    public partial ViewModelBase CurrentPage { get; set; }

    // The Controllers screen watches the controllers only while it's shown.
    partial void OnCurrentPageChanged(ViewModelBase value)
    {
        if (value != Controllers) Controllers?.Stop();
        if (value != ControllerSetup) ControllerSetup?.Stop();
    }

    public MainViewModel(DashboardViewModel dashboard, ILibraryRepository library, ISettingsStore settings,
        string dataRoot, HardwareMonitor? monitor = null, RemixExtension? remix = null, IProfileRepository? profiles = null)
    {
        Dashboard = dashboard;
        if (profiles != null)
        {
            var players = new ProfilesViewModel(profiles, id => Path.Combine(dataRoot, "Profiles", id.ToString()), settings);
            players.BackRequested += () => CurrentPage = Dashboard;
            players.ProfileChosen += p =>
            {
                var switched = p.Id != Dashboard.ProfileId;
                Dashboard.SetProfile(p);
                if (switched && !players.IsStartup) CurrentPage = Dashboard; // picked a player: back to their games
            };
            players.StartupFinished += () => CurrentPage = Dashboard;
            Profiles = players;
        }
        Library = new LibraryViewModel(library);
        Keys = new KeyBindings(settings);
        Gamepad = new GamepadInput(settings);
        if (remix != null && OperatingSystem.IsWindows())
        {
            var remixPads = new RemixPadSource(remix.Link);
            Gamepad.ExternalSource = remixPads.Snapshot;
            RemixPadCount = () => remixPads.Count;
            RemixGamePads = stick => remixPads.ForGameByPort(stick, s => ButtonMaps.Apply(s,
                ButtonMaps.Remap(ButtonMaps.Bits(s), s.IsSnes ? ButtonMaps.Snes : ButtonMaps.N64,
                    PadProfiles.MapFor(ControllerProfiles.RemixId(s.Port), s.IsSnes ? "snes" : "n64"))));
            RemixPadList = () => remixPads.Pads;
        }
        PadProfiles = new ControllerProfiles(settings);
        Controllers = new ControllersViewModel(Gamepad, PadProfiles, RemixPadList, remix != null,
            () => profiles?.GetAll().OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).Select(p => (p.Id, p.Name)).ToList() ?? []);
        ControllerSetup = new ControllerSetupViewModel(PadProfiles, Controllers.ReadBits,
            () => profiles?.GetAll().OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).Select(p => (p.Id, p.Name)).ToList() ?? []);
        Controls = new ControlsViewModel(Keys, Gamepad, () => RemixPadCount());
        Settings = new SettingsViewModel(settings, library, dataRoot)
        {
            ControlsSummary = () => (Gamepad.ConnectedCount + RemixPadCount()) switch
            {
                0 => "No controller",
                1 => "1 controller",
                var n => $"{n} controllers",
            },
        };
        Settings.RemixLinkChanged += _ => monitor?.ScanNow();
        var art = new OpenMega.Core.Artwork.GameArt(Path.Combine(dataRoot, "Artwork")) { AllowDownload = () => Settings.ArtOn };
        dashboard.Art = () => art;
        var tileArt = new TileArt(art);
        dashboard.TileArt = tileArt;
        dashboard.GameDatabaseFile = f => Launcher.RetroArchDatabase(f);
        dashboard.AllowLookups = () => Settings.ArtOn;
        dashboard.CartGameChanged += g => Hardware.SetCartGame(g);
        dashboard.BiosFolder = () => Launcher?.SystemFolder();
        dashboard.BiosDropFolder = id => BiosFiles.FolderFor(dataRoot, id);
        Settings.RescanArtRequested = () => { var n = tileArt.RescanMissing(); dashboard.ReloadPictures(); return n; };
        CurrentPage = dashboard;
        // When the app opens: who's playing? (after the intro), then the dashboard. Not for test runs.
        if (Profiles != null && Program.Options.ScreenshotPath is null && Program.Options.Play is null
            || Profiles != null && Environment.GetEnvironmentVariable("OPENMEGA_PICKER") == "1")
        {
            Profiles.StartUp(dashboard.ProfileId);
            CurrentPage = Profiles;
        }

        // Emulators: on first run, add RetroArch's cores if RetroArch is on this PC.
        var registry = new OpenMega.Core.Emulation.EmulatorRegistry(settings);
        if (settings.Get(ISettingsStore.GlobalScope, OpenMega.Core.Emulation.EmulatorRegistry.SettingsKey) is null
            && OpenMega.Core.Emulation.RetroArch.Find() is { } retroarch)
            registry.Save(OpenMega.Core.Emulation.RetroArch.EntriesFor(retroarch));
        UseOwnRetroArch(registry, dataRoot);
        // O-Mega's own emulator cores and BIOS folder (copied once from RetroArch's, which stays as it is).
        try
        {
            if (PlayerFiles.Adopt(dataRoot, registry) is { Length: > 0 } adopted && OperatingSystem.IsWindows())
                OpenMega.Hardware.RemixLink.Log("Player files: " + adopted);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (OperatingSystem.IsWindows()) OpenMega.Hardware.RemixLink.Log("Player files: couldn't copy (" + e.Message + ")");
        }
        // The cores that come with O-Mega: nothing to download or install.
        try
        {
            if (PlayerFiles.FromBundle(dataRoot, registry) is { Length: > 0 } bundled && OperatingSystem.IsWindows())
                OpenMega.Hardware.RemixLink.Log("Player files: " + bundled);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (OperatingSystem.IsWindows()) OpenMega.Hardware.RemixLink.Log("Player files: couldn't install the bundled cores (" + e.Message + ")");
        }
        // The BIOS folder: a folder per system; whatever the player dropped in goes where the emulators look.
        try
        {
            if (BiosFiles.Sync(dataRoot) is { Length: > 0 } bios && OperatingSystem.IsWindows())
                OpenMega.Hardware.RemixLink.Log("BIOS: " + bios);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (OperatingSystem.IsWindows()) OpenMega.Hardware.RemixLink.Log("BIOS: couldn't set up the BIOS folder (" + e.Message + ")");
        }
        OfferNewPlayerCores(registry, settings, PlayerFiles.Cores(dataRoot));
        AddNewRetroArchCores(registry);
        PreferBeetleSaturn(registry, settings);
        AddOwnStandalone(registry, Path.Combine(dataRoot, "Emulators", "xemu", "xemu.exe"));
        Emulators = new EmulatorsViewModel(registry) { OwnCores = PlayerFiles.Cores(dataRoot) };
        Settings.EmulatorsSummary = () => Emulators.Count switch { 0 => "None yet", 1 => "1 emulator", var n => $"{n} emulators" };
        Emulators.BackRequested += () => { Settings.Refresh(); CurrentPage = Settings; };

        Launcher = new GameLauncher(registry, library, settings, dataRoot, OperatingSystem.IsWindows() ? remix?.Link : null);
        Gamepad.IgnoredSlots = () => Launcher.VirtualSlots;
        NameSavedCartridges(library);
        RetryMissingDescriptions(library, settings);
        Dashboard.StartDescriptionSweep(() => Launcher.IsPlaying);
        // The Remix's controllers first (with their sticks and C buttons), then the PC's, as for RetroArch games.
        Launcher.GamePads = GamePadsInOrder;
        // A game is played as whoever Player 1's controller belongs to (Controllers screen), so it uses their saves.
        Launcher.ChoosePlayer = asked =>
        {
            if (profiles is null || Controllers.Player1Controller() is not { } pad
                || PadProfiles.PlayerFor(pad) is not { } owner || owner == asked) return asked;
            if (profiles.GetAll().FirstOrDefault(p => p.Id == owner) is not { } who) return asked; // that player was removed
            if (Dispatcher.UIThread.CheckAccess()) Dashboard.SetProfile(who);
            else Dispatcher.UIThread.Post(() => Dashboard.SetProfile(who));
            PlayingAs = who.Name;
            if (OperatingSystem.IsWindows()) OpenMega.Hardware.RemixLink.Log($"Controllers: Player 1 ({pad}) belongs to {who.Name}: playing as them");
            return owner;
        };
        dashboard.UpdateDetails(); // the highlighted game's year and description
        var extras = new GameExtras(settings, registry);
        // Each player has their own saves; the first player keeps the shared folders (and the saves already there).
        if (profiles != null)
            Launcher.SaveSubfolder = id => profiles.GetAll().OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).FirstOrDefault()?.Id == id ? null : Path.Combine("Players", id.ToString());
        GameMenu = new GameMenuViewModel(Launcher, settings);
        GameMenu.CloseRequested += CloseGameMenu;
        if (OperatingSystem.IsWindows())
        {
            var game = new GameViewModel();
            Game = game;
            game.DisplayFor = system => OpenMega.Core.Emulation.DisplayOptions.Load(settings, system);
            GameMenu.DisplayChanged += game.NotifyLayout;
            // Games play inside OpenMega: the game screen takes the emulator's window in.
            Launcher.Started += session =>
            {
                if (CurrentPage != game) _pageBeforeGame = CurrentPage;
                game.Begin(session);
                CurrentPage = game;
            };
        }
        Launcher.Ended += (title, played) =>
        {
            CloseGameMenu();
            if (Game is GameViewModel g && OperatingSystem.IsWindows()) g.End();
            if (CurrentPage == Game) CurrentPage = _pageBeforeGame ?? Dashboard;
            Dashboard.ReloadLibrary();
            if (Launcher.LastError is { } failed) Dashboard.ShowStatus(failed);
            else Dashboard.ShowStatus($"Finished {title} · played {(played.TotalMinutes >= 1 ? $"{(int)played.TotalMinutes} min" : $"{(int)played.TotalSeconds} s")}");
            WindowRestoreRequested?.Invoke();
        };
        Dashboard.Extras = extras;
        Dashboard.PlayRequested += game =>
        {
            // Switch to Player 1's controller's owner first, so the game's extras are theirs too.
            PlayingAs = null;
            var player = Launcher.ChoosePlayer?.Invoke(Dashboard.ProfileId) ?? Dashboard.ProfileId;
            var error = Launcher.Play(game.FilePath!, game.SystemId, game.Title, game.Id, player,
                extras: extras.Load(player, game));
            Dashboard.ShowStatus(error ?? (PlayingAs is { } who ? $"Playing {game.Title} as {who} (Player 1's controller)…" : $"Playing {game.Title}…"));
        };

        if (OperatingSystem.IsWindows()) WireSnOperator(library, settings, dataRoot);

        if (remix != null && OperatingSystem.IsWindows())
        {
            var cart = new CartridgeViewModel(remix.Link, Launcher, library, settings, dataRoot, () => Dashboard.ProfileId);
            // The dashboard names the cartridge, shows its picture and plays it with A.
            Dashboard.IdentifyCartridge = cart.Identify;
            Dashboard.EjectDisc = OpenMega.Hardware.DiscEject.Eject;
            Dashboard.PlayCartridge = cart.PlayNow;
            Dashboard.SaveCartridge = cart.SaveNow;
            cart.BackRequested += () => CurrentPage = Dashboard;
            cart.LibraryChanged += Dashboard.ReloadLibrary;
            Cartridge = cart;

            // Discs in the drive: named from their product code, copied once, played and saved.
            var discDb = new OpenMega.Core.Artwork.DiscDatabase(Path.Combine(dataRoot, "Artwork"), OpenMega.Core.Artwork.GameArt.Http)
                { AllowDownload = () => Settings.ArtOn };
            var discs = new DiscService(Launcher, library, dataRoot, () => Dashboard.ProfileId, discDb);
            discs.LibraryChanged += Dashboard.ReloadLibrary;
            Dashboard.PlayDisc = discs.PlayNow;
            Dashboard.DiscRemoved = discs.DiscRemoved;
            Dashboard.SaveDisc = discs.SaveNow;
            Dashboard.LookupDisc = discs.Lookup;

            // The controller driver that ships with O-Mega: asked the first time the dashboard opens, until the
            // user says yes or no (B asks again next start).
            Dashboard.InstallControllerDriver = async () =>
            {
                var error = await ControllerDriver.Install();
                if (error is null) Launcher.RecheckVirtualPads();
                OpenMega.Hardware.RemixLink.Log("Controller driver install: " + (error ?? "done"));
                return error;
            };
            Dashboard.NeverOfferDriver = () => settings.Set(ISettingsStore.GlobalScope, ControllerDriver.OfferKey, "never");
            var driverChecked = false;
            void MaybeOfferDriver()
            {
                if (driverChecked || CurrentPage != Dashboard || Launcher.IsPlaying || !Dashboard.CanOfferDriver) return;
                if (settings.Get(ISettingsStore.GlobalScope, ControllerDriver.OfferKey) == "never" || !Launcher.VirtualPadsWanted) return;
                driverChecked = true;
                if (ControllerDriver.Installed() || !ControllerDriver.CanInstall) return;
                Dashboard.OfferControllerDriver();
            }
            remix.Link.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(MaybeOfferDriver);
            PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CurrentPage)) MaybeOfferDriver(); };
            Settings.InstallDriver = Dashboard.InstallControllerDriver;
            // For checking how it looks (test mode): offer it straight away.
            if (Environment.GetEnvironmentVariable("OPENMEGA_OFFER_DRIVER") == "1")
                Avalonia.Threading.Dispatcher.UIThread.Post(Dashboard.OfferControllerDriver);
        }

        // Emulators: on a PC with none set up, offer to download the player's emulators.
        var setup = new EmulatorSetup(dataRoot, registry);
        Dashboard.EmulatorDownloadSize = EmulatorSetup.DownloadSize;
        Dashboard.SetUpEmulators = async (progress, cancel) =>
        {
            var error = await setup.Run(progress, cancel);
            Emulators.Refresh();
            return error;
        };
        Dashboard.UseOwnEmulators = () => Open("emulators");
        Dashboard.NeverOfferEmulatorSetup = () => settings.Set(ISettingsStore.GlobalScope, EmulatorSetup.OfferKey, "never");
        Emulators.SetUp = () => { CurrentPage = Dashboard; Dashboard.OfferEmulatorSetup(); };
        var setupChecked = false;
        void MaybeOfferSetup()
        {
            if (setupChecked || CurrentPage != Dashboard || Launcher.IsPlaying || Dashboard.IsGameOptionsOpen) return;
            setupChecked = true;
            var forced = Environment.GetEnvironmentVariable("OPENMEGA_OFFER_SETUP") == "1"; // test mode: show it anyway
            if (!forced && (settings.Get(ISettingsStore.GlobalScope, EmulatorSetup.OfferKey) == "never" || !setup.NothingSetUp())) return;
            Dashboard.OfferEmulatorSetup();
        }
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CurrentPage)) MaybeOfferSetup(); };
        Avalonia.Threading.Dispatcher.UIThread.Post(MaybeOfferSetup, Avalonia.Threading.DispatcherPriority.Background);
        if (Environment.GetEnvironmentVariable("OPENMEGA_OPEN_BIOS") is { Length: > 0 } biosSystem) // test mode
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Dashboard.ShowBiosList(biosSystem), Avalonia.Threading.DispatcherPriority.Background);

        Dashboard.OpenScreenRequested += Open;
        Settings.OpenScreenRequested += Open;
        Hardware.BackRequested += () => CurrentPage = Dashboard;
        Controllers.BackRequested += () => CurrentPage = Dashboard;
        Controllers.SetupRequested += pad => { ControllerSetup.Open(pad); CurrentPage = ControllerSetup; };
        ControllerSetup.BackRequested += () => { Controllers.Refresh(); CurrentPage = Controllers; };
        Library.BackRequested += () => CurrentPage = Dashboard;
        Settings.BackRequested += () => CurrentPage = Dashboard;
        Controls.BackRequested += () => { Settings.Refresh(); CurrentPage = Settings; };

        Library.LibraryChanged += added =>
        {
            Dashboard.ReloadLibrary();
            Dashboard.ShowStatus($"Added {added:N0} game{(added == 1 ? "" : "s")} to your library");
        };
        Settings.LibraryChanged += Dashboard.ReloadLibrary;
        Settings.ClockFormatChanged += _ => Dashboard.RefreshClock();
        Settings.FullscreenChanged += on => FullscreenChanged?.Invoke(on);

        Gamepad.Input += HandleInput;
        Gamepad.ConnectionChanged += n =>
        {
            Dashboard.ShowStatus(n == 0 ? "Controller disconnected" : "Controller connected");
            Settings.Refresh();
        };

        if (monitor != null)
        {
            Hardware.RescanRequested += monitor.ScanNow;
            monitor.Updated += snaps => Dispatcher.UIThread.Post(() => ApplyHardware(snaps));
            ApplyHardware(monitor.Latest);
        }
    }

    /// <summary>
    /// Players 1–4 for O-Mega's player, in the order chosen on the Controllers
    /// screen (the Remix's ports first, or the PC's controllers first). Called every frame by the game thread.
    /// </summary>
    private OpenMega.Libretro.PadState[] GamePadsInOrder(bool stickAsDpad)
    {
        // Each PC controller's own button choices (Controllers screen) apply before the game sees it.
        var pc = Gamepad.ReadForGame(withExternal: RemixGamePads is null).Select(p => PlayerPads.From(p.Slot < 0 ? p
            : ButtonMaps.Apply(p, ButtonMaps.Remap(ButtonMaps.Bits(p), ButtonMaps.Xbox, PadProfiles.MapFor(ControllerProfiles.PcId(p.Slot), "xbox"))), stickAsDpad));
        var remix = (RemixGamePads?.Invoke(stickAsDpad) ?? []).Select(r => r.Pad);
        return [.. (PadProfiles.RemixFirst ? remix.Concat(pc) : pc.Concat(remix)).Take(4)];
    }

    public void Open(string screen)
    {
        switch (screen)
        {
            case "addgames": Library.Refresh(); CurrentPage = Library; break;
            case "hardware": CurrentPage = Hardware; break;
            case "controllers": Controllers.Refresh(); CurrentPage = Controllers; break;
            case "settings": Settings.Refresh(); CurrentPage = Settings; break;
            case "power": CurrentPage = Dashboard; Dashboard.OfferPowerDown(); break;
            case "controls": Controls.Refresh(); CurrentPage = Controls; break;
            case "emulators": Emulators.Refresh(); CurrentPage = Emulators; break;
            case "profiles" when Profiles is ProfilesViewModel pv: pv.Refresh(Dashboard.ProfileId); CurrentPage = pv; break;
            case "cartridge" when Cartridge is CartridgeViewModel c && OperatingSystem.IsWindows():
                CurrentPage = c;
                _ = c.Open();
                break;
        }
    }

    private void ApplyHardware(IReadOnlyList<HardwareSnapshot> snaps)
    {
        if (snaps.Count == 0) return;
        Hardware.Update(snaps);
        Dashboard.UpdateHardware(snaps);
        Library.UpdateHardware(snaps);
    }

    private void OpenGameMenu()
    {
        if (GameMenuVisible || !Launcher.IsPlaying) return;
        Launcher.MenuOpen = true;
        Launcher.Pause();
        GameMenu.Open();
        GameMenuVisible = true;
        GameMenuShown?.Invoke(true);
    }

    /// <summary>
    /// OpenMega's own RetroArch (Data\Emulators\RetroArch) is used for every RetroArch entry when
    /// it's there: a current version, whose commands the in-game menu relies on. The user's own
    /// RetroArch install is left as it is.
    /// </summary>
    /// <summary>Epilogue's SN Operator: its SNES cartridge on the dashboard, played with its save, or saved to the library.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void WireSnOperator(ILibraryRepository library, ISettingsStore settings, string dataRoot)
    {
        var watcher = new SnOperatorWatcher(dataRoot, () => Launcher.IsPlaying, Launcher.RetroArchDatabase);
        watcher.Changed += c => { Dashboard.UpdateSnOperator(c); Hardware.SetSnOperator(watcher.Device, c); };
        watcher.DeviceChanged += d => { Dashboard.SetOperator(d?.Name); Hardware.SetSnOperator(d, watcher.Current); };
        Hardware.SetSnOperator(null, null);
        Hardware.RescanRequested += watcher.ScanNow; // Rescan looks for Operators too

        // The cart's own save goes along the first time (later the player's PC save is kept).
        void SeedSave(SnCart c, string romPath)
        {
            if (c.SramPath is null || Launcher.SaveFileFor(c.SystemId, romPath, Dashboard.ProfileId) is not { } save || File.Exists(save)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(save)!);
            File.Copy(c.SramPath, save);
        }

        Dashboard.PlaySn = c =>
        {
            try { SeedSave(c, c.RomPath!); } catch (IOException) { }
            var error = Launcher.Play(c.RomPath!, c.SystemId, c.Title, null, Dashboard.ProfileId);
            if (error is null) Dashboard.ShowStatus($"Playing {c.Title}…");
            return error;
        };
        Dashboard.SaveSn = c =>
        {
            try
            {
                var root = settings.Get(ISettingsStore.GlobalScope, CartridgeViewModel.FolderKey) is { Length: > 0 } f ? f : Path.Combine(dataRoot, "Cartridge Backups");
                var system = OpenMega.Core.Systems.KnownSystems.Get(c.SystemId);
                var folder = Path.Combine(root, system.Name);
                Directory.CreateDirectory(folder);
                // Named like the copy read from the cart, so both share one save.
                var rom = Path.Combine(folder, Path.GetFileName(c.RomPath!));
                var already = File.Exists(rom) && new FileInfo(rom).Length == new FileInfo(c.RomPath!).Length;
                if (!already) File.Copy(c.RomPath!, rom, overwrite: true);
                if (c.SramPath != null) File.Copy(c.SramPath, Path.ChangeExtension(rom, ".srm"), overwrite: true); // a backup of the cart's save
                SeedSave(c, rom);
                if (!library.GetLibrary(Dashboard.ProfileId).Any(e => string.Equals(e.Game.FilePath, rom, StringComparison.OrdinalIgnoreCase)))
                    library.AddGame(new Game { Title = c.Title, SystemId = c.SystemId, FilePath = rom });
                Dashboard.ReloadLibrary();
                return already ? $"{c.Title} is already saved; its save was backed up again." : $"Saved {c.Title} to this PC. It's in your library under {system.Name}.";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "Couldn't save it: " + e.Message; }
        };
    }

    /// <summary>
    /// With O-Mega's own player on: systems it has learned since (the 3D ones in beta81) are added to the list, once.
    /// One the player removed later stays removed.
    /// </summary>
    private static void OfferNewPlayerCores(OpenMega.Core.Emulation.EmulatorRegistry registry, ISettingsStore settings, string ownCores)
    {
        var known = settings.Get(ISettingsStore.GlobalScope, OpenMega.Core.Emulation.BuiltInPlayer.KnownKey) is { Length: > 0 } k
            ? k.Split(',') : OpenMega.Core.Emulation.BuiltInPlayer.FirstCores;
        var list = registry.Load();
        if (OpenMega.Core.Emulation.BuiltInPlayer.AddNew(list, OpenMega.Core.Emulation.BuiltInPlayer.CoresFolder(list, ownCores), known) > 0) registry.Save(list);
        settings.Set(ISettingsStore.GlobalScope, OpenMega.Core.Emulation.BuiltInPlayer.KnownKey, string.Join(",", OpenMega.Core.Emulation.BuiltInPlayer.AllPairs()));
    }

    private static void UseOwnRetroArch(OpenMega.Core.Emulation.EmulatorRegistry registry, string dataRoot)
    {
        var own = Path.Combine(dataRoot, "Emulators", "RetroArch", "retroarch.exe");
        if (!File.Exists(own)) return;
        var list = registry.Load();
        if (!list.Any(e => e.IsRetroArch))
        {
            registry.Save(list.Concat(OpenMega.Core.Emulation.RetroArch.EntriesFor(own)));
            return;
        }
        var changed = false;
        foreach (var e in list.Where(e => e.IsRetroArch && !string.Equals(e.Program, own, StringComparison.OrdinalIgnoreCase)))
        {
            e.Program = own;
            e.WorkingFolder = "";
            changed = true;
        }
        if (changed) registry.Save(list);
    }

    /// <summary>
    /// Once (beta71): Saturn games use Beetle Saturn, because YabaSanshiro shows only black with
    /// RetroArch 1.22.2. Its entry is moved first (added when its core is there); YabaSanshiro stays listed.
    /// </summary>
    private static void PreferBeetleSaturn(OpenMega.Core.Emulation.EmulatorRegistry registry, ISettingsStore settings)
    {
        const string key = "emulators.saturnBeetle";
        if (settings.Get(ISettingsStore.GlobalScope, key) is not null) return;
        var list = registry.Load();
        var yaba = list.FindIndex(e => e.IsRetroArch && e.Arguments.Contains("yabasanshiro", StringComparison.OrdinalIgnoreCase));
        if (yaba >= 0)
        {
            var beetle = list.FindIndex(e => e.IsRetroArch && e.Arguments.Contains("mednafen_saturn", StringComparison.OrdinalIgnoreCase));
            if (beetle < 0)
                beetle = OpenMega.Core.Emulation.RetroArch.EntriesFor(list[yaba].Program)
                    .FirstOrDefault(e => e.Arguments.Contains("mednafen_saturn", StringComparison.OrdinalIgnoreCase)) is { } added
                    ? AddAt(list, list.Count, added) : -1;
            if (beetle > yaba)
            {
                var entry = list[beetle];
                list.RemoveAt(beetle);
                list.Insert(yaba, entry);
            }
            registry.Save(list);
        }
        settings.Set(ISettingsStore.GlobalScope, key, "done");

        static int AddAt(List<OpenMega.Core.Emulation.EmulatorConfig> l, int i, OpenMega.Core.Emulation.EmulatorConfig e) { l.Insert(i, e); return i; }
    }

    /// <summary>A standalone emulator OpenMega installed itself (Data\Emulators\…), added once.</summary>
    private static void AddOwnStandalone(OpenMega.Core.Emulation.EmulatorRegistry registry, string program)
    {
        if (!File.Exists(program)) return;
        var list = registry.Load();
        if (list.Any(e => string.Equals(e.Program, program, StringComparison.OrdinalIgnoreCase))) return;
        list.Add(OpenMega.Core.Emulation.EmulatorPresets.For(program));
        registry.Save(list);
    }

    /// <summary>
    /// A core put into RetroArch later (e.g. a PlayStation one) is added for the systems
    /// that have no emulator yet; nothing the user set up is changed.
    /// </summary>
    private static void AddNewRetroArchCores(OpenMega.Core.Emulation.EmulatorRegistry registry)
    {
        var list = registry.Load();
        var added = false;
        foreach (var exe in list.Where(e => e.IsRetroArch && File.Exists(e.Program)).Select(e => e.Program).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            foreach (var entry in OpenMega.Core.Emulation.RetroArch.EntriesFor(exe))
            {
                var known = list.Any(e => string.Equals(e.Program, entry.Program, StringComparison.OrdinalIgnoreCase) && e.Arguments == entry.Arguments);
                var needed = entry.Systems.Any(s => !list.Any(e => e.Systems.Contains(s, StringComparer.OrdinalIgnoreCase)));
                if (known || !needed) continue;
                list.Add(entry);
                added = true;
            }
        if (added) registry.Save(list);
    }

    private void CloseGameMenu()
    {
        if (!GameMenuVisible) return;
        GameMenuVisible = false;
        Launcher.MenuOpen = false;
        Launcher.Resume();
        GameMenuShown?.Invoke(false);
    }

    /// <summary>Gets first look at every input; returns true to swallow it.</summary>
    public Func<bool>? InputGate { get; set; }

    public void HandleInput(InputAction action)
    {
        if (InputGate?.Invoke() == true) return; // the intro took it (to skip)
        if (Environment.GetEnvironmentVariable("OPENMEGA_TRACE") is { Length: > 0 } trace)
            File.AppendAllText(trace, $"{DateTime.Now:HH:mm:ss.fff} {action} playing={Launcher.IsPlaying} menu={GameMenuVisible} page={CurrentPage.GetType().Name}\n");
        // While a game runs, controllers belong to the game, except Right + Start for the in-game menu.
        if (Launcher.IsPlaying)
        {
            if (GameMenuVisible) GameMenu.HandleInput(action);
            else if (action == InputAction.GameMenu) OpenGameMenu();
            return;
        }
        if (CurrentPage == Game) return; // a game is starting

        // Global shortcuts from the dashboard.
        if (CurrentPage == Dashboard)
        {
            if (action == InputAction.Menu) { Open("hardware"); return; }
            if (action == InputAction.AddGames) { Open("addgames"); return; }
        }
        if (CurrentPage is IInputHandler h) h.HandleInput(action);
        Navigated?.Invoke(); // the window keeps the highlighted item on screen
    }

    /// <summary>
    /// Once, after the description search got better (1.1.9.6): games where it found nothing are looked up again
    /// the next time the player stops on them.
    /// </summary>
    private static void RetryMissingDescriptions(ILibraryRepository library, ISettingsStore settings)
    {
        const string key = "descriptions.search";
        if (settings.Get(ISettingsStore.GlobalScope, key) == "2") return;
        try
        {
            var again = 0;
            foreach (var g in library.GetLibrary(0).Select(e => e.Game).Where(g => g.Description == ""))
            {
                library.SetGameInfo(g.Id, null, null);
                again++;
            }
            settings.Set(ISettingsStore.GlobalScope, key, "2");
            if (again > 0 && OperatingSystem.IsWindows()) OpenMega.Hardware.RemixLink.Log($"Library: {again} games without a description will be looked up again");
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.Data.Common.DbException) { }
    }

    /// <summary>
    /// Saved N64 cartridges named after their label ("Starfox64") get the game's proper name ("Star Fox 64"), from the
    /// game code in the file name, so box art and descriptions are found. Names the player changed are left alone.
    /// </summary>
    private void NameSavedCartridges(ILibraryRepository library)
    {
        try
        {
            if (Launcher.RetroArchDatabase("Nintendo - Nintendo 64.rdb") is not { } rdb) return;
            var renamed = new List<string>();
            foreach (var g in library.GetLibrary(0).Select(e => e.Game).Where(g => g.SystemId == "n64" && g.FilePath != null))
                if (OpenMega.Core.Artwork.GameDatabase.CartridgeTitle(rdb, g.FilePath!, g.Title) is { } title)
                {
                    library.SetTitle(g.Id, title);
                    library.SetGameInfo(g.Id, null, null); // look its description up again, by the proper name
                    renamed.Add($"{g.Title} → {title}");
                }
            if (renamed.Count > 0)
            {
                if (OperatingSystem.IsWindows()) OpenMega.Hardware.RemixLink.Log("Library: named saved cartridges: " + string.Join(", ", renamed));
                Dashboard.ReloadLibrary();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Raised after menu input is handled (not in games), so the window can scroll to the highlighted item.</summary>
    public event Action? Navigated;
}
