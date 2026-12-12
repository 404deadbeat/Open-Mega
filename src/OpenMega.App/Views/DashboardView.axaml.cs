using Avalonia.Platform.Storage;
using Avalonia.Controls;
using Avalonia.Threading;
using OpenMega.App.ViewModels;

namespace OpenMega.App.Views;

public partial class DashboardView : UserControl
{
    /// <summary>Tile widths including their margins; must match Border.tile in OpenMegaStyles.axaml.</summary>
    private const double GameSlot = 220, SystemSlot = 324;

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

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        // Console tiles are wider than game tiles: recount the columns whenever the grid changes.
        if (DataContext is DashboardViewModel vm)
        {
            vm.Tiles.CollectionChanged += (_, _) => UpdateColumns(TileList.Bounds.Width);
            vm.PickImage = PickImageAsync;
            vm.PickPatch = PickPatchAsync;
            vm.PickFile = PickAnyFileAsync;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(DashboardViewModel.GameOptionIndex) || vm.GameOptionIndex < 0) return;
                var i = vm.GameOptionIndex;
                Dispatcher.UIThread.Post(() => GameOptionsList.ContainerFromIndex(i)?.BringIntoView(), DispatcherPriority.Background);
            };
        }
    }

    private async Task<string?> PickImageAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return null;
        var result = await sp.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Choose box art",
            AllowMultiple = false,
            FileTypeFilter = [Avalonia.Platform.Storage.FilePickerFileTypes.ImageAll],
        });
        return result.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<string?> PickAnyFileAsync(string title)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return null;
        var result = await sp.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = title, AllowMultiple = false });
        return result.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<string?> PickPatchAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return null;
        var result = await sp.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Choose a patch",
            AllowMultiple = false,
            FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Patches (.ips, .bps, .ups)") { Patterns = ["*.ips", "*.bps", "*.ups"] }],
        });
        return result.FirstOrDefault()?.TryGetLocalPath();
    }

    private void UpdateColumns(double width)
    {
        if (DataContext is not DashboardViewModel vm || width <= 0) return;
        var usable = width - TileList.Padding.Left - TileList.Padding.Right;
        var slot = vm.Tiles.FirstOrDefault() is SystemTileViewModel or CompanyTileViewModel ? SystemSlot : GameSlot;
        vm.Columns = Math.Max(1, (int)(usable / slot));
    }
}
