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
        /// <summary>--input Right,Right,Favorite : input actions replayed before --screenshot captures.</summary>
        public List<OpenMega.Core.Models.InputAction> Input { get; } = [];
        public int? Width { get; set; }
        public int? Height { get; set; }
    }

    public static StartupOptions Options { get; } = new();

    [STAThread]
    public static void Main(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Missing value for {args[i]}");
            switch (args[i].ToLowerInvariant())
            {
                case "--screenshot": Options.ScreenshotPath = Next(); Options.Windowed = true; break;
                case "--export-logo": Options.ExportLogoDir = Next(); break;
                case "--data": Options.DataDir = Next(); break;
                case "--windowed": Options.Windowed = true; break;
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
