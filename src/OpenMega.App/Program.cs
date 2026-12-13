using Avalonia;

namespace OpenMega.App;

sealed class Program
{
    public sealed class StartupOptions
    {
        /// <summary>--screenshot file.png : render the main window to a PNG and exit (used for automated UI checks).</summary>
        public string? ScreenshotPath { get; set; }
        /// <summary>--export-logo dir : write the logo as PNGs + openmega.ico and exit.</summary>
        public string? ExportLogoDir { get; set; }
        /// <summary>--data dir : use a different data folder (testing).</summary>
        public string? DataDir { get; set; }
        /// <summary>--windowed : ignore the fullscreen setting.</summary>
        public bool Windowed { get; set; }
        /// <summary>--open emulators : start on a screen (testing).</summary>
        public string? OpenScreen { get; set; }
        /// <summary>--play rom.z64 n64 : start a game once the window is open (testing).</summary>
        public (string Rom, string System)? Play { get; set; }
        /// <summary>--fake-cart "Title|CODE" : show a cartridge on the banner without the Remix (testing).</summary>
        public string? FakeCart { get; set; }
        /// <summary>--input Right,Right,Favorite : input actions replayed before --screenshot captures.</summary>
        public List<OpenMega.Core.Models.InputAction> Input { get; } = [];
        /// <summary>Extra pause before input n (from "wait:ms" steps).</summary>
        public Dictionary<int, int> Pauses { get; } = [];
        /// <summary>Right-stick frames before input n ("scroll:30" down, "scroll:-30" up).</summary>
        public Dictionary<int, int> Scrolls { get; } = [];
        /// <summary>--wait ms : extra wait before --screenshot captures (testing).</summary>
        public int Wait { get; set; }
        public int? Width { get; set; }
        public int? Height { get; set; }
    }

    public static StartupOptions Options { get; } = new();

    private static int CoreTest(string dll, string game, int frames, string png, string systemDir)
    {
        var log = Path.ChangeExtension(png, ".txt");
        try
        {
            var saves = Path.Combine(Path.GetTempPath(), "omega-core-test-saves");
            Directory.CreateDirectory(saves);
            File.WriteAllText(log, "");
            void Step(string s) => File.AppendAllText(log, s + "\n");
            OpenMega.Libretro.LibretroCore.Log = s => Step("core: " + s);
            OpenMega.Libretro.LibretroCore.TraceShutdown = true;
            OpenMega.Libretro.LibretroCore.TraceRequests = Environment.GetEnvironmentVariable("OPENMEGA_CORE_TRACE") == "1";
            Step("loading core");
            // OPENMEGA_TEST_OPTIONS="key=value;key=value": emulator settings, as the app gives them.
            var testOptions = (Environment.GetEnvironmentVariable("OPENMEGA_TEST_OPTIONS") ?? "")
                .Split(';', StringSplitOptions.RemoveEmptyEntries).Select(o => o.Split('=', 2)).Where(o => o.Length == 2)
                .ToDictionary(o => o[0], o => o[1]);
            using var core = new OpenMega.Libretro.LibretroCore(dll, systemDir, saves, testOptions);
            Step("core started; loading game");
            long audio = 0;
            core.Audio = s => audio += s.Length / 2;
            // Test switches: a patch to apply, and cheat codes (separated by |).
            var patch = Environment.GetEnvironmentVariable("OPENMEGA_TEST_PATCH") is { Length: > 0 } tp ? tp : null;
            if (!core.Load(game, patch)) { File.WriteAllText(log, "load failed: " + core.LastMessage); return 2; }
            Step("game loaded; running");
            if (Environment.GetEnvironmentVariable("OPENMEGA_TEST_CHEATS") is { Length: > 0 } tc)
            {
                core.SetCheats(tc.Split('|'));
                Step("cheats on: " + tc);
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < frames; i++)
            {
                // Press Start for a moment halfway, to get past a title screen.
                core.Pads[0] = i >= frames / 2 && i < frames / 2 + 6 ? OpenMega.Libretro.PadButtons.Start : 0;
                core.Run();
            }
            var ms = sw.Elapsed.TotalMilliseconds;
            // Sound and pictures over the last stretch of the run, per frame (the pace the player keeps).
            long audioBefore = audio, pictures = 0;
            core.FrameReady += () => pictures++;
            for (var i = 0; i < 300; i++) core.Run();
            Step($"last 300 frames: {(audio - audioBefore) / 300.0:F0} sound frames each (expected {core.SampleRate / core.Fps:F0}), {pictures} pictures");
            // Save state check: save to a file, run on, load it back and run the same frames again:
            // the picture must come out the same both times.
            var statePath = Path.Combine(saves, "check.state1");
            var stateCheck = "save state: none";
            if (core.SaveState() is { } state)
            {
                OpenMega.Libretro.StateFiles.Write(statePath, state);
                for (var i = 0; i < 90; i++) core.Run();
                var first = core.Frame.ToArray();
                var loaded = core.LoadState(OpenMega.Libretro.StateFiles.Read(statePath));
                for (var i = 0; i < 90; i++) core.Run();
                stateCheck = $"save state: loaded={loaded}, same picture after 90 frames={first.AsSpan().SequenceEqual(core.Frame)}";
                File.Delete(statePath);
            }
            if (Environment.GetEnvironmentVariable("OPENMEGA_TEST_STATE") is { Length: > 0 } ts)
                stateCheck += $"\nRetroArch state {Path.GetFileName(ts)}: loaded={core.LoadState(OpenMega.Libretro.StateFiles.Read(ts))}";
            if (stateCheck.Contains("RetroArch state")) for (var i = 0; i < 30; i++) core.Run();
            // OPENMEGA_TEST_DISC=path: hand the core another disc, then swap to it the way the player does.
            if (Environment.GetEnvironmentVariable("OPENMEGA_TEST_DISC") is { Length: > 0 } td)
            {
                var added = core.AddDisc(td);
                var before = core.DiscCount;
                var opened = core.OpenTrayWith(before - 1);
                for (var i = 0; i < 30; i++) core.Run();
                core.CloseTray();
                for (var i = 0; i < 600; i++) core.Run();
                stateCheck += $"\ndiscs: can change={core.CanChangeDiscs}, added={added}, count={before}, swapped={opened}, now disc {core.CurrentDisc + 1}";
            }
            OpenMega.Libretro.Png.Save(png, core.Frame, core.Width, core.Height);
            File.AppendAllText(log,
                $"{core.Name} {core.Version} · {core.Width}x{core.Height} {core.Format} · {core.Fps:F2} fps, {core.SampleRate:F0} Hz, aspect {core.AspectRatio:F3}\n" +
                $"{frames} frames in {ms:F0} ms ({frames * 1000 / ms:F0} fps flat out) · {audio} sound frames ({audio / (frames / core.Fps):F0}/s)\n" +
                $"save RAM {core.SaveRam.Length} bytes · save state {core.SaveState()?.Length ?? 0} bytes · options {core.Options.Count}\n" +
                (Environment.GetEnvironmentVariable("OPENMEGA_TEST_PEEK") is { Length: > 0 } peek && core.SystemRam.Length > Convert.ToInt32(peek, 16)
                    ? $"memory {peek} = {core.SystemRam[Convert.ToInt32(peek, 16)]:X2}\n" : "") +
                $"stick reads: {core.AnalogReads} · rumble asked: {core.RumbleAsked} · turned {core.Rotation} quarter(s)\n" + stateCheck + "\n" +
                (core.LastMessage is { } m ? "message: " + m + "\n" : ""));
            return 0;
        }
        catch (Exception e)
        {
            File.WriteAllText(log, e.ToString());
            return 1;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static int ReadCartTool(string outFile, string com)
    {
        var log = new System.Text.StringBuilder();
        void Log(string s) { log.AppendLine($"{DateTime.Now:HH:mm:ss.fff}  {s}"); File.WriteAllText(outFile + ".log", log.ToString()); }
        try
        {
            using var link = new OpenMega.Hardware.RemixLink();
            link.Open(com);
            Log($"open={link.IsOpen} {link.LastError}");
            var until = DateTime.Now.AddSeconds(8);
            while (DateTime.Now < until && (link.ModuleType is null || !link.CartridgeInserted)) Thread.Sleep(100);
            Log($"module={link.ModuleType} cart={link.CartridgeInserted} pads={string.Join(",", link.ConnectedPorts)}");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var lastMb = -1L;
            void Progress(long done, long total) { if (done / (1 << 20) != lastMb) { lastMb = done / (1 << 20); Log($"{lastMb} MB"); } }
            if (link.IsSnesModule)
            {
                var block = link.ReadSnesHeader();
                var h = OpenMega.Core.Emulation.SnesHeader.TryParse(block) ?? throw new InvalidDataException("no SNES header: " + Convert.ToHexString(block, 0xC0, 32));
                Log($"header title='{h.Title}' map={h.MapMode:X2} size={h.RomBytes / 1024} KB region={h.RegionName} checksum={h.Checksum:X4} fromC0={h.ReadsFromC0}");
                var snes = link.ReadSnesCartridge(h.RomBytes, h.ReadsFromC0, Progress);
                Log($"read {snes.Length} bytes in {sw.Elapsed.TotalSeconds:F1}s, checksum matches={OpenMega.Core.Emulation.SnesHeader.ChecksumMatches(snes, h.Checksum)}");
                File.WriteAllBytes(outFile, snes);
                Thread.Sleep(1500);
                Log($"module after read={link.ModuleType} cart={link.CartridgeInserted}");
                return 0;
            }
            var rom = link.ReadCartridge(Progress);
            Log($"read {rom.Length} bytes in {sw.Elapsed.TotalSeconds:F1}s");
            File.WriteAllBytes(outFile, rom);
            var info = OpenMega.Core.Emulation.N64Rom.TryParse(rom);
            Log($"title='{info?.Title}' code={info?.GameCode} v{info?.Version} cic={info?.CicChip} checksum={OpenMega.Core.Emulation.N64Rom.VerifyChecksum(rom)?.ToString() ?? "unknown"}");
            Thread.Sleep(1500);
            Log($"pads after read={string.Join(",", link.ConnectedPorts)}");
            return 0;
        }
        catch (Exception ex)
        {
            Log("FAILED: " + ex);
            return 1;
        }
    }

    [STAThread]
    /// <summary>
    /// Ends the process at once when an emulator core stayed in memory after it was unloaded (Dolphin): its
    /// leftover threads would otherwise keep O-Mega from closing. Called only after everything is saved.
    /// </summary>
    private static void EndIfCoreStayed()
    {
        if (Environment.GetEnvironmentVariable("OPENMEGA_EXIT_TRACE") is { Length: > 0 } trace)
            File.AppendAllText(trace, $"end: core stayed={OpenMega.Libretro.LibretroCore.CoreStayedLoaded}\n");
        if (!OpenMega.Libretro.LibretroCore.CoreStayedLoaded) return;
        TerminateProcess(GetCurrentProcess(), (uint)Environment.ExitCode);
    }

    [System.Runtime.InteropServices.DllImport("kernel32")] private static extern nint GetCurrentProcess();
    [System.Runtime.InteropServices.DllImport("kernel32")] private static extern bool TerminateProcess(nint process, uint code);

    public static void Main(string[] args)
    {
        // --remix-speed log.txt SERIAL [COMx] : measure how often controller states arrive, then exit.
        if (args.Length >= 3 && args[0].Equals("--remix-speed", StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsWindows())
        {
            using var link = new OpenMega.Hardware.RemixLink();
            var gaps = new List<double>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            double last = -1;
            link.PadState += _ => { var t = sw.Elapsed.TotalMilliseconds; if (last >= 0) lock (gaps) gaps.Add(t - last); last = t; };
            link.PollTimes = [];
            link.Open(args.Length > 3 ? args[3] : "COM3", args[2]);
            Thread.Sleep(9000);
            var rt = link.PollTimes.ToList();
            rt.Sort();
            File.WriteAllText(args[1] + ".rt", rt.Count == 0 ? "none" :
                $"round trip: min {rt[0]:F1} · median {rt[rt.Count / 2]:F1} · max {rt[^1]:F1} ms · buckets " +
                string.Join(" ", rt.GroupBy(x => (int)x).OrderBy(g => g.Key).Select(g => $"{g.Key}ms:{g.Count()}")));
            lock (gaps)
            {
                gaps.Sort();
                File.WriteAllText(args[1], gaps.Count == 0
                    ? $"no controller states (latency {link.LatencyMs} ms, error {link.LastError})"
                    : $"chip latency {link.LatencyMs} ms · {gaps.Count} states · between states: median {gaps[gaps.Count / 2]:F1} ms, 95% under {gaps[(int)(gaps.Count * 0.95)]:F1} ms · ~{1000 / gaps.Average():F0} per second");
            }
            return;
        }

        // --player-test core.dll game "system folder" out.txt : O-Mega's player with no window and no sound: 10 s at normal
        // speed, 5 s fast forward, then rewind 5 s; logs frames run and the rewind result.
        if (args.Length >= 5 && args[0].Equals("--player-test", StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsWindows())
        {
            var saves = Path.Combine(Path.GetTempPath(), "omega-player-test");
            Directory.CreateDirectory(saves);
            var player = new OpenMega.Libretro.CorePlayer(args[1], args[2], args[3], saves, Path.Combine(saves, "test.srm")) { Mute = true };
            using var ready = new ManualResetEventSlim();
            player.Ready += ready.Set;
            player.Start();
            ready.Wait(60000);
            var lines = new List<string>();
            void Note(string s) { lines.Add($"{DateTime.Now:HH:mm:ss.f} {s}"); File.WriteAllLines(args[4], lines); }
            Note($"started: {player.CoreName} {(player.Error ?? "")}");
            Thread.Sleep(10000);
            var normal = player.FramesRun;
            Note($"10 s normal: {normal} frames, rewind {(player.RewindOff ? "off (" + player.RewindNote + ")" : player.RewindSeconds + " s")}");
            player.FastForward = true;
            Thread.Sleep(5000);
            player.FastForward = false;
            var fast = player.FramesRun - normal;
            Note($"5 s fast forward: {fast} frames ({fast / 5.0:F0}/s)");
            var before = player.RewindSeconds;
            player.Pause();
            var rewinding = player.Rewind(5);
            var back = rewinding.Wait(10000) && rewinding.Result;
            Note($"rewind 5 s: {back}, seconds kept {before} -> {player.RewindSeconds}");
            player.Resume();
            Thread.Sleep(2000);
            Note($"still running after rewind: {!player.HasExited}, frames {player.FramesRun}");
            player.Stop();
            Note("stopped " + (player.Error ?? "OK"));
            return;
        }

        // --core-test core.dll game frames out.png [system folder] : run a game in O-Mega's own player with no
        // window for that many frames, save the picture, exit (checks the built-in player without disturbing anyone).
        if (args.Length >= 5 && args[0].Equals("--core-test", StringComparison.OrdinalIgnoreCase))
        {
            // On the game thread, as in the player (a big stack, and it never ends while the program runs).
            using var done = new ManualResetEventSlim();
            OpenMega.Libretro.GameThread.Run(() =>
            {
                try
                {
                var system = args.Length > 5 ? args[5] : Path.GetDirectoryName(args[4])!;
                Environment.ExitCode = CoreTest(args[1], args[2], int.Parse(args[3]), args[4], system);
                // OPENMEGA_TEST_TWICE=1: the same game again in the same run (a core loaded a second time).
                if (Environment.ExitCode == 0 && Environment.GetEnvironmentVariable("OPENMEGA_TEST_TWICE") == "1")
                    Environment.ExitCode = CoreTest(args[1], args[2], int.Parse(args[3]), Path.ChangeExtension(args[4], null) + "-again.png", system);
            }
            finally { done.Set(); }
            });
            done.Wait();
            EndIfCoreStayed();
            return;
        }

        // --read-cart out.z64 [COMx] : read the cartridge in the Remix's module to a file, log next to it, exit.
        if (args.Length >= 2 && args[0].Equals("--read-cart", StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsWindows())
        {
            Environment.ExitCode = ReadCartTool(args[1], args.Length > 2 ? args[2] : "COM3");
            return;
        }
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Missing value for {args[i]}");
            switch (args[i].ToLowerInvariant())
            {
                case "--screenshot": Options.ScreenshotPath = Next(); Options.Windowed = true; break;
                case "--export-logo": Options.ExportLogoDir = Next(); break;
                case "--data": Options.DataDir = Next(); break;
                case "--windowed": Options.Windowed = true; break;
                case "--wait": Options.Wait = int.Parse(Next()); break;
                case "--open": Options.OpenScreen = Next(); break;
                case "--play": Options.Play = (Next(), Next()); break;
                case "--fake-cart": Options.FakeCart = Next(); break;
                case "--input":
                    // "wait:3000" pauses the replay (a save takes a moment).
                    foreach (var step in Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        if (step.StartsWith("wait:")) Options.Pauses[Options.Input.Count] = Options.Pauses.GetValueOrDefault(Options.Input.Count) + int.Parse(step[5..]);
                        else if (step.StartsWith("scroll:")) Options.Scrolls[Options.Input.Count] = int.Parse(step[7..]);
                        else Options.Input.Add(Enum.Parse<OpenMega.Core.Models.InputAction>(step));
                    break;
                case "--size":
                    var parts = Next().Split('x');
                    Options.Width = int.Parse(parts[0]); Options.Height = int.Parse(parts[1]);
                    break;
            }
        }

        if (Options.ExportLogoDir is { } logoDir)
        {
            BuildAvaloniaApp().SetupWithoutStarting();
            Tools.LogoExporter.Export(logoDir);
            return;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        EndIfCoreStayed();
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
