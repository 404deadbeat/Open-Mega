using System.IO.Compression;
using System.Runtime.Versioning;

namespace OpenMega.Libretro;

/// <summary>
/// O-Mega's own player: runs one game with a libretro core on a thread of its own, with sound,
/// controllers and battery saves. The picture is picked up with <see cref="CopyFrame"/>.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class CorePlayer : IDisposable
{
    private readonly string _dll, _game, _systemDir, _saveDir, _saveFile;
    private readonly IReadOnlyDictionary<string, string> _options;
    private readonly ManualResetEventSlim _ended = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly ManualResetEventSlim _started = new();
    private readonly object _frameLock = new();
    private int[] _front = [];
    private int _frameWidth, _frameHeight, _frameNumber;
    private volatile bool _paused;
    private readonly Queue<Action<LibretroCore>> _jobs = new();
    private string? _extracted;

    /// <summary>Buttons held on each player's controller (index 0 = player 1); read once per frame.</summary>
    public Func<PadState[]>? Pads { get; set; }
    /// <summary>Shakes a PC controller: (XInput user index, strong motor, weak motor), 0..65535 each.</summary>
    public Action<int, ushort, ushort>? Rumble { get; set; }
    private readonly int[] _rumbleSlot = [-1, -1, -1, -1];
    private readonly (ushort Strong, ushort Weak)[] _rumbleSent = new (ushort, ushort)[4];

    /// <summary>A patch file to apply as the game loads (the game file isn't changed), or null.</summary>
    public string? Patch { get; init; }
    /// <summary>Unpacks a .7z game (archive, the files the core takes) and returns the game file in it; run on the game thread.</summary>
    public Func<string, IReadOnlyCollection<string>, string>? Unpack7z { get; init; }
    /// <summary>The game's other discs, handed to the core after it loads (games on several discs).</summary>
    public IReadOnlyList<string> OtherDiscs { get; init; } = [];
    /// <summary>The discs the core holds (0 until it runs, or when it can't change discs), and the one in the drive.</summary>
    public int DiscCount { get; private set; }
    public int CurrentDisc { get; private set; }
    private int _closeTrayIn;

    /// <summary>Runs the game at 3× (with the sound of every third frame).</summary>
    public bool FastForward { get; set; }
    /// <summary>Game frames run so far (fast forward counts all three).</summary>
    public long FramesRun { get; private set; }
    private bool _muteFrame;

    /// <summary>Snapshots for rewind, one a second, oldest first (only on the game thread).</summary>
    private readonly LinkedList<byte[]> _rewind = new();
    private long _rewindBytes;
    private int _slowSnapshots;
    private const long RewindBudget = 256L * 1024 * 1024;
    private const int RewindMost = 60;
    /// <summary>Rewind is off for this game: its snapshots are too big or too slow to take every second.</summary>
    public bool RewindOff { get; private set; }
    /// <summary>Why rewind is off (size and time of the first snapshot), for logs.</summary>
    public string? RewindNote { get; private set; }
    /// <summary>How many seconds back the game can go.</summary>
    public int RewindSeconds { get; private set; }
    /// <summary>Cheat codes to turn on once the game runs.</summary>
    public IReadOnlyList<string> Cheats { get; init; } = [];
    /// <summary>A save state to load as soon as the game runs (continuing after a restart), or null.</summary>
    public string? LoadStateAtStart { get; init; }

    /// <summary>No sound (test runs).</summary>
    public bool Mute { get; init; }

    public bool HasExited { get; private set; }
    /// <summary>Why the game stopped by itself (it couldn't load, or the core failed), or null.</summary>
    public string? Error { get; private set; }
    public string CoreName { get; private set; } = "";
    public float AspectRatio { get; private set; } = 4f / 3;
    /// <summary>The game is played with the handheld on its side (the emulator turns the picture a quarter turn).</summary>
    public bool Turned { get; private set; }
    public bool Paused => _paused;
    /// <summary>Raised (on the game thread) once the game is running, or has failed to.</summary>
    public event Action? Ready;
    /// <summary>Raised (on the game thread) when the game has stopped and its save is written.</summary>
    public event Action? Exited;

    public CorePlayer(string coreDll, string gamePath, string systemDir, string saveDir, string saveFile,
        IReadOnlyDictionary<string, string>? options = null)
    {
        _dll = coreDll;
        _game = gamePath;
        _systemDir = systemDir;
        _saveDir = saveDir;
        _saveFile = saveFile;
        _options = options ?? new Dictionary<string, string>();
    }

    public void Start() => GameThread.Run(Run);

    /// <summary>Waits until the game runs (or failed). True if it runs.</summary>
    public bool WaitUntilReady(int ms) => _started.Wait(ms) && Error is null && !HasExited;

    public void Pause() => _paused = true;
    public void Resume() => _paused = false;

    /// <summary>Runs something on the game thread between frames (save states, reset, options).</summary>
    public Task<T> Do<T>(Func<LibretroCore, T> job)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_jobs) _jobs.Enqueue(core =>
        {
            try { done.SetResult(job(core)); } catch (Exception e) { done.SetException(e); }
        });
        if (HasExited) done.TrySetCanceled();
        return done.Task;
    }

    public Task Reset() => Do(core => { core.Reset(); return true; });

    private void SendRumble(int port, ushort strong, ushort weak)
    {
        if (_rumbleSent[port] == (strong, weak)) return;
        _rumbleSent[port] = (strong, weak);
        if (_rumbleSlot[port] >= 0) try { Rumble?.Invoke(_rumbleSlot[port], strong, weak); } catch { }
    }

    private void StopRumble() { for (var p = 0; p < 4; p++) SendRumble(p, 0, 0); }

    private void TakeSnapshot(LibretroCore core)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        if (core.SaveState() is not { } state) { RewindOff = true; return; }
        // A game whose snapshot is big or slow would stutter or eat memory: no rewind for it.
        // One slow snapshot happens (the first often is); three in a row means the game would stutter.
        _slowSnapshots = watch.Elapsed.TotalMilliseconds > 12 ? _slowSnapshots + 1 : 0;
        if (state.Length > 40 * 1024 * 1024 || _slowSnapshots >= 3)
        {
            _rewind.Clear(); _rewindBytes = 0; RewindSeconds = 0;
            RewindOff = true;
            RewindNote = $"snapshot {state.Length / 1024 / 1024.0:F1} MB in {watch.Elapsed.TotalMilliseconds:F0} ms";
            return;
        }
        _rewind.AddLast(state);
        _rewindBytes += state.Length;
        while (_rewind.Count > RewindMost || _rewindBytes > RewindBudget) { _rewindBytes -= _rewind.First!.Value.Length; _rewind.RemoveFirst(); }
        RewindSeconds = _rewind.Count;
    }

    /// <summary>Goes back about <paramref name="seconds"/> seconds (as far as the snapshots reach).</summary>
    public Task<bool> Rewind(int seconds) => Do(core =>
    {
        if (_rewind.Count == 0) return false;
        // The newest snapshot is up to a second old, so it counts as the first second back.
        for (var i = 1; i < Math.Min(seconds, _rewind.Count); i++) { _rewindBytes -= _rewind.Last!.Value.Length; _rewind.RemoveLast(); }
        var ok = core.LoadState(_rewind.Last!.Value);
        RewindSeconds = _rewind.Count;
        return ok;
    });

    /// <summary>
    /// Changes to disc <paramref name="index"/> (in the order the core holds them) like the real console: the tray
    /// opens, the disc goes in, and the tray closes half a second later, so the game notices the change.
    /// </summary>
    public Task<bool> ChangeDisc(int index) => Do(core =>
    {
        if (!core.OpenTrayWith(index)) return false;
        CurrentDisc = index;
        _closeTrayIn = 30;
        return true;
    });

    /// <summary>Saves the game to a state file, with the picture beside it (<paramref name="path"/> + ".png").</summary>
    public Task<bool> SaveState(string path) => Do(core =>
    {
        if (core.SaveState() is not { } data) return false;
        StateFiles.Write(path, data);
        if (core.Width > 0) Png.Save(path + ".png", core.Frame, core.Width, core.Height);
        return true;
    });

    /// <summary>Loads a state file (O-Mega's, or RetroArch's for the same core).</summary>
    public Task<bool> LoadState(string path) => Do(core => File.Exists(path) && core.LoadState(StateFiles.Read(path)));

    /// <summary>Saves the picture as it is now.</summary>
    public Task<bool> Screenshot(string path) => Do(core =>
    {
        if (core.Width == 0) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Png.Save(path, core.Frame, core.Width, core.Height);
        return true;
    });

    /// <summary>
    /// The newest picture: copies it into <paramref name="target"/> (resized if needed) when it's newer
    /// than <paramref name="lastNumber"/>. Returns the picture's number.
    /// </summary>
    public int CopyFrame(ref int[] target, out int width, out int height, int lastNumber)
    {
        lock (_frameLock)
        {
            width = _frameWidth;
            height = _frameHeight;
            if (_frameNumber == lastNumber || _front.Length == 0) return _frameNumber;
            if (target.Length != _front.Length) target = new int[_front.Length];
            Array.Copy(_front, target, _front.Length);
            return _frameNumber;
        }
    }

    /// <summary>Asks the game to stop (its save is written first) and waits up to <paramref name="ms"/>.</summary>
    public bool Stop(int ms = 5000)
    {
        _stop.Cancel();
        return _ended.Wait(ms);
    }

    public void Dispose()
    {
        Stop();
        _stop.Dispose();
    }

    private void Run()
    {
        AudioOut? audio = null;
        LibretroCore? core = null;
        byte[] lastSave = [];
        try
        {
            Directory.CreateDirectory(_saveDir);
            core = new LibretroCore(_dll, _systemDir, _saveDir, _options);
            CoreName = core.Name;
            var path = GameFile(core);
            if (!core.Load(path, Patch))
            {
                Error = core.LastMessage ?? $"{core.Name} couldn't load this game.";
                return;
            }
            AspectRatio = core.AspectRatio;

            // The battery save (the same file RetroArch uses, so both keep the same progress).
            if (File.Exists(_saveFile) && core.SaveRam is { Length: > 0 } ram)
            {
                var saved = File.ReadAllBytes(_saveFile);
                saved.AsSpan(0, Math.Min(saved.Length, ram.Length)).CopyTo(ram);
            }
            lastSave = core.SaveRam.ToArray();
            if (Cheats.Count > 0) core.SetCheats(Cheats);
            foreach (var disc in OtherDiscs) core.AddDisc(disc);
            DiscCount = core.CanChangeDiscs ? core.DiscCount : 0;
            CurrentDisc = core.CurrentDisc;
            if (LoadStateAtStart is { } start && File.Exists(start))
                try { core.LoadState(StateFiles.Read(start)); } catch (Exception e) when (e is IOException or InvalidDataException) { }

            audio = new AudioOut();
            if (Mute) audio.SetVolume(0);
            core.Audio = s => { if (!_muteFrame) audio.Write(s, core.SampleRate); };
            core.FrameReady += () =>
            {
                lock (_frameLock)
                {
                    if (_front.Length != core.Frame.Length) _front = new int[core.Frame.Length];
                    Array.Copy(core.Frame, _front, core.Frame.Length);
                    _frameWidth = core.Width;
                    _frameHeight = core.Height;
                    _frameNumber++;
                }
            };
            _started.Set();
            Ready?.Invoke();

            var clock = System.Diagnostics.Stopwatch.StartNew();
            var nextFrame = 0.0;
            var lastSaveCheck = clock.Elapsed.TotalSeconds;
            var wasPaused = false;
            var stats = Environment.GetEnvironmentVariable("OPENMEGA_PLAYER_STATS") is { Length: > 0 } sp ? sp : null;
            double statStart = clock.Elapsed.TotalSeconds, statBufferMin = double.MaxValue;
            long statFrames = 0, statDry = 0;
            double statSlowest = 0;
            var statSlow = 0;
            int statPictures = _frameNumber;
            var lastSnapshot = 0.0; // seconds on the clock
            while (!_stop.IsCancellationRequested)
            {
                RunJobs(core);
                if (_paused)
                {
                    wasPaused = true;
                    StopRumble();
                    Thread.Sleep(10);
                    continue;
                }
                if (wasPaused)
                {
                    // Back from the menu: start the clocks again, without the sound from before.
                    wasPaused = false;
                    audio.Clear();
                    nextFrame = clock.Elapsed.TotalMilliseconds;
                }

                if (Pads?.Invoke() is { } pads)
                    for (var p = 0; p < 4; p++)
                    {
                        var s = p < pads.Length ? pads[p] : default;
                        core.Pads[p] = s.Buttons;
                        var sticks = core.Sticks[p];
                        sticks[0] = s.LeftX; sticks[1] = s.LeftY; sticks[2] = s.RightX; sticks[3] = s.RightY;
                        if (s.RumbleSlot != _rumbleSlot[p]) { SendRumble(p, 0, 0); _rumbleSlot[p] = s.RumbleSlot; }
                    }
                var runStart = clock.Elapsed.TotalMilliseconds;
                // Fast forward: two extra frames, silent, before the one whose sound plays.
                if (FastForward)
                {
                    _muteFrame = true;
                    try { core.Run(); core.Run(); } finally { _muteFrame = false; }
                    FramesRun += 2;
                }
                core.Run();
                FramesRun++;
                // A snapshot for rewind every second of play (by the clock: some cores run fewer frames than they say).
                if (!RewindOff && clock.Elapsed.TotalSeconds - lastSnapshot >= 1) { lastSnapshot = clock.Elapsed.TotalSeconds; TakeSnapshot(core); }
                if (_closeTrayIn > 0 && --_closeTrayIn == 0) core.CloseTray();
                for (var p = 0; p < 4; p++) SendRumble(p, core.Rumble[p][0], core.Rumble[p][1]);
                AspectRatio = core.AspectRatio;
                // On its side: the emulator turned the picture, or sends it taller than wide itself (Handy does).
                Turned = core.Rotation % 2 == 1 || core.AspectRatio is > 0 and < 1;
                var runMs = clock.Elapsed.TotalMilliseconds - runStart;

                if (audio.IsOpen) audio.WaitForRoom(_stop.Token);
                else
                {
                    // No sound device: keep time with the clock instead.
                    nextFrame += 1000 / core.Fps;
                    var wait = nextFrame - clock.Elapsed.TotalMilliseconds;
                    if (wait > 1) Thread.Sleep((int)wait);
                    else if (wait < -100) nextFrame = clock.Elapsed.TotalMilliseconds;
                }

                // Battery saves are written when they change (checked every few seconds), like a real cartridge.
                var now = clock.Elapsed.TotalSeconds;
                if (now - lastSaveCheck > 3)
                {
                    lastSaveCheck = now;
                    lastSave = WriteSaveIfChanged(core, lastSave);
                }

                // OPENMEGA_PLAYER_STATS=file: how smoothly it runs, every 5 seconds.
                if (stats != null)
                {
                    statFrames++;
                    statBufferMin = Math.Min(statBufferMin, audio.BufferedMs);
                    statSlowest = Math.Max(statSlowest, runMs);
                    if (runMs > 30) statSlow++;
                    if (now - statStart >= 5)
                    {
                        var seconds = now - statStart;
                        var dryMs = (audio.DryFrames - statDry) * 1000.0 / 48000;
                        File.AppendAllText(stats,
                            $"{DateTime.Now:HH:mm:ss} {core.Name} {core.Width}x{core.Height}: {statFrames / seconds:F1} frames/s, " +
                            $"{(_frameNumber - statPictures) / seconds:F1} pictures/s, sound buffer low {statBufferMin:F0} ms, " +
                            $"gaps {dryMs:F0} ms, slowest frame {statSlowest:F0} ms, frames over 30 ms: {statSlow}{(core.Graphics is { } g ? " · " + g : "")}\n");
                        statStart = now; statFrames = 0; statPictures = _frameNumber; statDry = audio.DryFrames; statBufferMin = double.MaxValue; statSlowest = 0; statSlow = 0;
                    }
                }
            }
        }
        catch (Exception e)
        {
            Error = e.Message;
        }
        finally
        {
            try { if (core != null && Error is null) WriteSaveIfChanged(core, lastSave); } catch (IOException) { }
            StopRumble();
            audio?.Dispose();
            lock (_jobs) { foreach (var job in _jobs) try { job(null!); } catch { } _jobs.Clear(); }
            core?.Dispose();
            if (_extracted != null) try { Directory.Delete(Path.GetDirectoryName(_extracted)!, true); } catch (IOException) { }
            HasExited = true;
            _started.Set();
            _ended.Set();
            Exited?.Invoke();
        }
    }

    private void RunJobs(LibretroCore core)
    {
        while (true)
        {
            Action<LibretroCore> job;
            lock (_jobs) { if (_jobs.Count == 0) return; job = _jobs.Dequeue(); }
            job(core);
        }
    }

    private byte[] WriteSaveIfChanged(LibretroCore core, byte[] last)
    {
        var ram = core.SaveRam;
        if (ram.Length == 0 || ram.SequenceEqual(last)) return last;
        var copy = ram.ToArray();
        Directory.CreateDirectory(Path.GetDirectoryName(_saveFile)!);
        var temp = _saveFile + ".writing";
        File.WriteAllBytes(temp, copy);
        File.Move(temp, _saveFile, overwrite: true);
        return copy;
    }

    /// <summary>The game file to hand the core: a .zip is unpacked first unless the core takes zips itself.</summary>
    private string GameFile(LibretroCore core)
    {
        if (_game.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) && Unpack7z is { } unpack
            && !core.Extensions.Contains("7z", StringComparer.OrdinalIgnoreCase))
            return unpack(_game, core.Extensions);
        if (!_game.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || core.Extensions.Contains("zip", StringComparer.OrdinalIgnoreCase))
            return _game;
        using var zip = ZipFile.OpenRead(_game);
        var entry = zip.Entries.FirstOrDefault(e => core.Extensions.Contains(Path.GetExtension(e.Name).TrimStart('.'), StringComparer.OrdinalIgnoreCase))
                    ?? zip.Entries.Where(e => e.Length > 0).OrderByDescending(e => e.Length).First();
        var dir = Path.Combine(Path.GetTempPath(), "omega-game-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        // Named after the zip, so the core (and its save) use the game's name.
        _extracted = Path.Combine(dir, Path.GetFileNameWithoutExtension(_game) + Path.GetExtension(entry.Name));
        entry.ExtractToFile(_extracted);
        return _extracted;
    }
}
