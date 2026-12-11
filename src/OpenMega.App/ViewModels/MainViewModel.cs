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

    public EmulatorsViewModel Emulators { get; }
    public GameLauncher Launcher { get; }
    /// <summary>The cartridge screen (Windows, with the Remix extension).</summary>
    public ViewModelBase? Cartridge { get; }

    /// <summary>A game closed: the window should come back to the front.</summary>
    public event Action? WindowRestoreRequested;

    /// <summary>The window applies full-screen changes made on the Settings screen.</summary>
    public event Action<bool>? FullscreenChanged;

    [ObservableProperty]
    public partial ViewModelBase CurrentPage { get; set; }

    public MainViewModel(DashboardViewModel dashboard, ILibraryRepository library, ISettingsStore settings,
        string dataRoot, HardwareMonitor? monitor = null, RemixExtension? remix = null)
    {
        Dashboard = dashboard;
        Library = new LibraryViewModel(library);
        Keys = new KeyBindings(settings);
        Gamepad = new GamepadInput(settings);
        if (remix != null && OperatingSystem.IsWindows())
        {
            var remixPads = new RemixPadSource(remix.Link);
            Gamepad.ExternalSource = remixPads.Snapshot;
            RemixPadCount = () => remixPads.Count;
        }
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
        CurrentPage = dashboard;

        // Emulators: on first run, add RetroArch's cores if RetroArch is on this PC.
        var registry = new OpenMega.Core.Emulation.EmulatorRegistry(settings);
        if (settings.Get(ISettingsStore.GlobalScope, OpenMega.Core.Emulation.EmulatorRegistry.SettingsKey) is null
            && OpenMega.Core.Emulation.RetroArch.Find() is { } retroarch)
            registry.Save(OpenMega.Core.Emulation.RetroArch.EntriesFor(retroarch));
        Emulators = new EmulatorsViewModel(registry);
        Settings.EmulatorsSummary = () => Emulators.Count switch { 0 => "None yet", 1 => "1 emulator", var n => $"{n} emulators" };
        Emulators.BackRequested += () => { Settings.Refresh(); CurrentPage = Settings; };

        Launcher = new GameLauncher(registry, library, dataRoot, OperatingSystem.IsWindows() ? remix?.Link : null);
        Launcher.Ended += (title, played) =>
        {
            Dashboard.ReloadLibrary();
            Dashboard.ShowStatus($"Finished {title} · played {(played.TotalMinutes >= 1 ? $"{(int)played.TotalMinutes} min" : $"{(int)played.TotalSeconds} s")}");
            WindowRestoreRequested?.Invoke();
        };
        Dashboard.PlayRequested += game =>
        {
            var error = Launcher.Play(game.FilePath!, game.SystemId, game.Title, game.Id, Dashboard.ProfileId);
            Dashboard.ShowStatus(error ?? $"Playing {game.Title}…");
        };

        if (remix != null && OperatingSystem.IsWindows())
        {
            var cart = new CartridgeViewModel(remix.Link, Launcher, library, settings, dataRoot, () => Dashboard.ProfileId);
            cart.BackRequested += () => CurrentPage = Dashboard;
            cart.LibraryChanged += Dashboard.ReloadLibrary;
            Cartridge = cart;
        }

        Dashboard.OpenScreenRequested += Open;
        Settings.OpenScreenRequested += Open;
        Hardware.BackRequested += () => CurrentPage = Dashboard;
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

    public void Open(string screen)
    {
        switch (screen)
        {
            case "addgames": Library.Refresh(); CurrentPage = Library; break;
            case "hardware": CurrentPage = Hardware; break;
            case "settings": Settings.Refresh(); CurrentPage = Settings; break;
            case "controls": Controls.Refresh(); CurrentPage = Controls; break;
            case "emulators": Emulators.Refresh(); CurrentPage = Emulators; break;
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

    public void HandleInput(InputAction action)
    {
        // While a game runs, controllers belong to the game.
        if (Launcher.IsPlaying) return;

        // Global shortcuts from the dashboard.
        if (CurrentPage == Dashboard)
        {
            if (action == InputAction.Menu) { Open("hardware"); return; }
            if (action == InputAction.AddGames) { Open("addgames"); return; }
        }
        if (CurrentPage is IInputHandler h) h.HandleInput(action);
    }
}
