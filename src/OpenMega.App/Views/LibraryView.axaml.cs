using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenMega.App.ViewModels;

namespace OpenMega.App.Views;

public partial class LibraryView : UserControl
{
    public LibraryView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not LibraryViewModel vm) return;
            vm.PickFolder = PickFolderAsync;
            // Keep the focused folder on screen in a long list.
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(LibraryViewModel.FocusIndex) && vm.FocusIndex > 0)
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => FolderList.ContainerFromIndex(vm.FocusIndex - 1)?.BringIntoView());
            };
        };
    }

    private async Task<string?> PickFolderAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return null;
        var start = Directory.Exists(@"F:\All Retro Games") ? await sp.TryGetFolderFromPathAsync(@"F:\All Retro Games") : null;
        var result = await sp.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose a folder with games",
            AllowMultiple = false,
            SuggestedStartLocation = start,
        });
        return result.FirstOrDefault()?.TryGetLocalPath();
    }
}
