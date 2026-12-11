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

            var hardware = OperatingSystem.IsWindows()
                ? new OpenMega.Hardware.HardwareMonitor([new OpenMega.Hardware.RemixExtension()], TimeSpan.FromSeconds(3))
                : null;
            var main = new MainViewModel(new DashboardViewModel(library, settings, profile), library, settings, paths.DataRoot, hardware);
            desktop.Exit += (_, _) => { hardware?.Dispose(); main.Gamepad.Dispose(); };
            desktop.MainWindow = new MainWindow(settings) { DataContext = main };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
