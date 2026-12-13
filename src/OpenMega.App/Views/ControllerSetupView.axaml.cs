using Avalonia.Controls;
using Avalonia.Threading;
using OpenMega.App.ViewModels;

namespace OpenMega.App.Views;

public partial class ControllerSetupView : UserControl
{
    public ControllerSetupView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ControllerSetupViewModel vm)
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName != nameof(ControllerSetupViewModel.FocusIndex)) return;
                    // Keep the focused row on screen.
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (RowList.ContainerFromIndex(vm.FocusIndex) is { } row) row.BringIntoView();
                    }, DispatcherPriority.Background);
                };
        };
    }
}
