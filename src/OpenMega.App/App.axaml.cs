using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using OpenMega.App.ViewModels;
using OpenMega.App.Views;
using OpenMega.Core;
using OpenMega.Core.Services;
using OpenMega.Data;

namespace OpenMega.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Composition root — everything is local and offline.
            var paths = new AppPaths(Program.Options.DataDir);
            var db = new OpenMegaDatabase(paths.DatabaseFile);
            ILibraryRepository library = new SqliteLibraryRepository(db);
            IProfileRepository profiles = new SqliteProfileRepository(db);
            ISettingsStore settings = new SqliteSettingsStore(db);

            var profile = profiles.GetAll().FirstOrDefault() ?? profiles.Create("Player 1", "#22D3C5");
            profiles.MarkUsed(profile.Id);
            paths.ProfileFolder(profile.Id);
            DemoLibrarySeeder.SeedIfEmpty(library, profile.Id);

            OpenMega.Hardware.RemixExtension? remix = null;
            OpenMega.Hardware.HardwareMonitor? hardware = null;
            if (OperatingSystem.IsWindows())
            {
                // The module loader (Remix link) is on unless turned off in Settings.
                remix = new OpenMega.Hardware.RemixExtension(() => settings.Get(ISettingsStore.GlobalScope, SettingsViewModel.RemixLinkKey) != "false");
                hardware = new OpenMega.Hardware.HardwareMonitor([remix], TimeSpan.FromSeconds(3));
                remix.Link.Changed += hardware.ScanNow; // module/cartridge/controller changes show up at once
            }
            OpenMega.Hardware.RemixLink.LogPath = Path.Combine(paths.DataRoot, "Logs", "remix.log");
            var main = new MainViewModel(new DashboardViewModel(library, settings, profile), library, settings, paths.DataRoot, hardware, remix, profiles);
            desktop.Exit += (_, _) => { if (OperatingSystem.IsWindows()) OpenMega.App.Services.DisplayModes.RestoreAll(); hardware?.Dispose(); remix?.Link.Dispose(); main.Gamepad.Dispose(); main.Launcher.Dispose(); };
            main.Dashboard.PowerDown = () => desktop.Shutdown();
            var window = new MainWindow(settings) { DataContext = main };
            main.InputGate = window.SkipIntro;
            main.Gamepad.Scroll += window.ScrollPage;
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
