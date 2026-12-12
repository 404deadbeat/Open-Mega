using Avalonia.Controls;
using OpenMega.App.ViewModels;

namespace OpenMega.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is SettingsViewModel vm)
                vm.PropertyChanged += (_, e) =>
                {
                    // Keep the chosen line of a long list (resolutions) on screen.
                    if (e.PropertyName == nameof(SettingsViewModel.ChoiceIndex) && vm.ChoiceIndex >= 0)
                        Avalonia.Threading.Dispatcher.UIThread.Post(() => PickList.ContainerFromIndex(vm.ChoiceIndex)?.BringIntoView());
                };
        };
    }
}
