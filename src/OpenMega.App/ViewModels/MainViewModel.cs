using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenMega.App.Input;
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

    private void Open(string screen)
    {
        switch (screen)
        {
            case "addgames": Library.Refresh(); CurrentPage = Library; break;
            case "hardware": CurrentPage = Hardware; break;
            case "settings": Settings.Refresh(); CurrentPage = Settings; break;
            case "controls": Controls.Refresh(); CurrentPage = Controls; break;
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
        // Global shortcuts from the dashboard.
        if (CurrentPage == Dashboard)
        {
            if (action == InputAction.Menu) { Open("hardware"); return; }
            if (action == InputAction.AddGames) { Open("addgames"); return; }
        }
        if (CurrentPage is IInputHandler h) h.HandleInput(action);
    }
}
