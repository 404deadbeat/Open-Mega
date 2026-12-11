using CommunityToolkit.Mvvm.ComponentModel;
using OpenMega.Core.Models;

namespace OpenMega.App.ViewModels;

public interface IInputHandler
{
    void HandleInput(InputAction action);
}

public partial class MainViewModel(DashboardViewModel dashboard) : ViewModelBase
{
    [ObservableProperty]
    public partial ViewModelBase CurrentPage { get; set; } = dashboard;

    public DashboardViewModel Dashboard { get; } = dashboard;

    public void HandleInput(InputAction action)
    {
        if (CurrentPage is IInputHandler h) h.HandleInput(action);
    }
}
