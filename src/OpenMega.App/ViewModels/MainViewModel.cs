using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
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

    [ObservableProperty]
    public partial ViewModelBase CurrentPage { get; set; }

    public MainViewModel(DashboardViewModel dashboard, ILibraryRepository library, HardwareMonitor? monitor = null)
    {
        Dashboard = dashboard;
        Library = new LibraryViewModel(library);
        CurrentPage = dashboard;

        Hardware.BackRequested += () => CurrentPage = Dashboard;
        Library.BackRequested += () => CurrentPage = Dashboard;
        Library.LibraryChanged += added =>
        {
            Dashboard.ReloadLibrary();
            Dashboard.ShowStatus($"Added {added:N0} game{(added == 1 ? "" : "s")} to your library");
        };

        if (monitor != null)
        {
            Hardware.RescanRequested += monitor.ScanNow;
            monitor.Updated += snaps => Dispatcher.UIThread.Post(() => ApplyHardware(snaps));
            ApplyHardware(monitor.Latest);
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
        if (CurrentPage == Dashboard)
        {
            if (action == InputAction.Menu) { CurrentPage = Hardware; return; }
            if (action == InputAction.AddGames) { Library.Refresh(); CurrentPage = Library; return; }
        }
        if (CurrentPage is IInputHandler h) h.HandleInput(action);
    }
}
