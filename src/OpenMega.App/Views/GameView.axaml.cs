using System.Runtime.Versioning;
using Avalonia.Controls;
using OpenMega.App.Controls;
using OpenMega.App.ViewModels;

namespace OpenMega.App.Views;

[SupportedOSPlatform("windows")]
public partial class GameView : UserControl
{
    private GameViewModel? _vm;

    public GameView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm != null) _vm.WindowFound -= Attach;
        _vm = DataContext as GameViewModel;
        if (_vm != null) _vm.WindowFound += Attach;
    }

    private void Attach(nint hwnd) => this.FindControl<EmulatorHost>("Host")?.Attach(hwnd);
}
