using Avalonia.Controls;
using Avalonia.Threading;
using OpenMega.App.ViewModels;

namespace OpenMega.App.Views;

public partial class ControllersView : UserControl
{
    public ControllersView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ControllersViewModel vm)
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName != nameof(ControllersViewModel.FocusIndex)) return;
                    // Keep the focused row on screen.
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (RowList.ContainerFromIndex(vm.FocusIndex) is { } row) row.BringIntoView();
                    }, DispatcherPriority.Background);
                };
        };
    }
}
