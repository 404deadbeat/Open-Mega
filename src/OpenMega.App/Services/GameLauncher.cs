using System.Diagnostics;
using System.Runtime.Versioning;
using Avalonia.Threading;
using OpenMega.Core.Emulation;
using OpenMega.Core.Models;
using OpenMega.Core.Systems;
using OpenMega.Core.Services;
using OpenMega.Hardware;

namespace OpenMega.App.Services;

/// <summary>Starts games in the user's emulators and keeps track of the one that's running.</summary>
public sealed class GameLauncher : IDisposable
{
    private readonly EmulatorRegistry _emulators;
    private readonly ILibraryRepository _library;
    private readonly string _dataRoot;
    private readonly RemixLink? _remix;
    private RetroArchRemote? _remote;
    private Process? _process;

    public GameLauncher(EmulatorRegistry emulators, ILibraryRepository library, string dataRoot, RemixLink? remix)
    {
        _emulators = emulators;
        _library = library;
        _dataRoot = dataRoot;
        _remix = remix;
        if (remix != null && OperatingSystem.IsWindows()) remix.PadState += ForwardPad;
    }

    public bool IsPlaying => _process is { HasExited: false };
    public string? PlayingTitle { get; private set; }

    /// <summary>Raised on the UI thread when the game closes: (title, how long it ran).</summary>
    public event Action<string, TimeSpan>? Ended;

    /// <summary>Starts <paramref name="romPath"/>. Returns null on success, or what went wrong.</summary>
    public string? Play(string romPath, string systemId, string title, long? gameId, long profileId)
    {
        if (IsPlaying) return $"“{PlayingTitle}” is still running. Close it first.";
        if (!File.Exists(romPath)) return $"The game file is missing: {romPath}";
        var emu = _emulators.For(systemId);
        if (emu is null)
            return $"No emulator is set up for {KnownSystems.Get(systemId).Name}. Add one in Settings → Emulators.";

        string? extra = null;
        if (emu.IsRetroArch)
        {
            try { extra = $"--config \"{RetroArchConfig(emu.Program)}\""; }
            catch (IOException) { /* fall back to RetroArch's own settings */ }
        }

        Process process;
        try
        {
            process = Process.Start(EmulatorLaunch.StartInfo(emu, romPath, systemId, extra))
                      ?? throw new InvalidOperationException("It didn't start.");
        }
        catch (Exception ex)
        {
            return $"Couldn't start {emu.Name}: {ex.Message}";
        }

        _process = process;
        PlayingTitle = title;
        if (emu.IsRetroArch) _remote ??= new RetroArchRemote();
        var started = DateTime.Now;
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            var played = DateTime.Now - started;
            if (gameId is { } id) _library.RecordPlay(profileId, id, played);
            _process = null;
            PlayingTitle = null;
            Ended?.Invoke(title, played);
        });
        return null;
    }

    /// <summary>
    /// RetroArch reads its settings from a copy, so the user's own retroarch.cfg is never changed.
    /// The copy only adds the network remote, which carries Remix controllers into the game.
    /// </summary>
    private string RetroArchConfig(string retroarchExe)
    {
        var source = Path.Combine(Path.GetDirectoryName(retroarchExe)!, "retroarch.cfg");
        var folder = Path.Combine(_dataRoot, "Emulators");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, "retroarch-openmega.cfg");

        var overrides = new Dictionary<string, string>
        {
            ["network_remote_enable"] = "true",
            ["network_remote_base_port"] = RetroArchRemote.BasePort.ToString(),
        };
        for (var p = 1; p <= 4; p++) overrides[$"network_remote_enable_user_p{p}"] = "true";

        var lines = File.Exists(source) ? File.ReadAllLines(source).ToList() : [];
        for (var i = 0; i < lines.Count; i++)
        {
            var key = lines[i].Split('=', 2)[0].Trim();
            if (overrides.Remove(key, out var value)) lines[i] = $"{key} = \"{value}\"";
        }
        lines.AddRange(overrides.Select(kv => $"{kv.Key} = \"{kv.Value}\""));
        File.WriteAllLines(target, lines);
        return target;
    }

    /// <summary>Remix module controller → RetroPad, laid out like an N64 controller in RetroArch's N64 cores.</summary>
    [SupportedOSPlatform("windows")]
    private void ForwardPad(RemixPadState s)
    {
        if (_remote is null || !IsPlaying || _remix is null) return;
        var player = Math.Max(0, _remix.ConnectedPorts.ToList().IndexOf(s.Port));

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
        _remote.Update(player, b, [Axis(s.StickX), Axis(-s.StickY), cx, cy]);
    }

    public void Dispose()
    {
        _remote?.Dispose();
    }
}
