using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenMega.Core.Hardware;
using OpenMega.Core.Models;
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

    [ObservableProperty]
    public partial ViewModelBase CurrentPage { get; set; }

    public MainViewModel(DashboardViewModel dashboard, HardwareMonitor? monitor = null)
    {
        Dashboard = dashboard;
        CurrentPage = dashboard;

        Hardware.BackRequested += () => CurrentPage = Dashboard;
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
    }

    public void HandleInput(InputAction action)
    {
        if (CurrentPage == Dashboard && action == InputAction.Menu)
        {
            CurrentPage = Hardware;
            return;
        }
        if (CurrentPage is IInputHandler h) h.HandleInput(action);
    }
}
