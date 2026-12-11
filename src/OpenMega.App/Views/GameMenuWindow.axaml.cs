using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using OpenMega.App.ViewModels;

namespace OpenMega.App.Views;

/// <summary>
/// The in-game menu. It's a see-through window laid over OpenMega's window, because the
/// emulator's picture is its own window and would cover anything drawn inside OpenMega's.
/// </summary>
public partial class GameMenuWindow : Window
{
    private GameMenuViewModel? _vm;

    public GameMenuWindow()
    {
        InitializeComponent();
        WindowDecorations = WindowDecorations.None;
        ShowActivated = false;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm != null) _vm.SubSelectionChanged -= ScrollTo;
        _vm = DataContext as GameMenuViewModel;
        if (_vm != null) _vm.SubSelectionChanged += ScrollTo;
    }

    /// <summary>Keeps the selected tile of the second row on screen.</summary>
    private void ScrollTo(int index) => Dispatcher.UIThread.Post(() =>
        this.FindControl<ItemsControl>("SubRow")?.ContainerFromIndex(index)?.BringIntoView(), DispatcherPriority.Background);

    /// <summary>Covers <paramref name="owner"/>'s content area exactly.</summary>
    public void Cover(Window owner)
    {
        var origin = owner.PointToScreen(new Point(0, 0));
        Position = origin;
        Width = owner.ClientSize.Width;
        Height = owner.ClientSize.Height;
    }
}
