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
        if (_vm != null) _vm.PlayerReady -= ShowPlayer;
        if (_vm != null) _vm.WindowFound -= Attach;
        if (_vm != null) _vm.LayoutChanged -= Relayout;
        _vm = DataContext as GameViewModel;
        if (_vm != null) { _vm.WindowFound += Attach; _vm.LayoutChanged += Relayout; _vm.PlayerReady += ShowPlayer; }
    }

    private void Attach(nint hwnd)
    {
        if (this.FindControl<EmulatorHost>("Host") is not { } host) return;
        // RetroArch games: O-Mega shapes the picture (screen shape, pixel-perfect), live.
        if (_vm is { } vm) host.Layout = vm.Layout;
        host.Attach(hwnd);
    }

    private void ShowPlayer(OpenMega.Libretro.CorePlayer player)
    {
        if (this.FindControl<CoreScreen>("Screen") is not { } screen) return;
        if (_vm is { } vm) screen.Layout = vm.Layout;
        if (_vm?.Session is { } session) screen.Filter = () => session.Filter;
        screen.Show(player);
    }

    /// <summary>The display choices changed: reshape the game now.</summary>
    private void Relayout()
    {
        this.FindControl<EmulatorHost>("Host")?.Relayout();
        this.FindControl<CoreScreen>("Screen")?.InvalidateVisual();
    }
}
