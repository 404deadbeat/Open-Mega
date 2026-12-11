using Avalonia.Controls;
using Avalonia.Threading;
using OpenMega.App.ViewModels;

namespace OpenMega.App.Views;

public partial class DashboardView : UserControl
{
    /// <summary>Tile width including its margin; must match Border.tile in OpenMegaStyles.axaml.</summary>
    private const double TileSlot = 220;

    public DashboardView()
    {
        InitializeComponent();

        TileList.SizeChanged += (_, e) => UpdateColumns(e.NewSize.Width);
        TileList.SelectionChanged += (_, _) =>
        {
            var i = TileList.SelectedIndex;
            if (i < 0) return;
            Dispatcher.UIThread.Post(() => TileList.ScrollIntoView(i), DispatcherPriority.Background);
        };
    }

    private void UpdateColumns(double width)
    {
        if (DataContext is not DashboardViewModel vm) return;
        var usable = width - TileList.Padding.Left - TileList.Padding.Right;
        vm.Columns = Math.Max(1, (int)(usable / TileSlot));
    }
}
