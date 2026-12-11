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
        /// <summary>--input Right,Right,Favorite : input actions replayed before --screenshot captures.</summary>
        public List<OpenMega.Core.Models.InputAction> Input { get; } = [];
        public int? Width { get; set; }
        public int? Height { get; set; }
    }

    public static StartupOptions Options { get; } = new();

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
            var rom = link.ReadCartridge((done, total) => { if (done / (1 << 20) != lastMb) { lastMb = done / (1 << 20); Log($"{lastMb} MB"); } });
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
    public static void Main(string[] args)
    {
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
                case "--open": Options.OpenScreen = Next(); break;
                case "--input":
                    Options.Input.AddRange(Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(Enum.Parse<OpenMega.Core.Models.InputAction>));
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
