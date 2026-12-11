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
            if (DataContext is LibraryViewModel vm) vm.PickFolder = PickFolderAsync;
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
