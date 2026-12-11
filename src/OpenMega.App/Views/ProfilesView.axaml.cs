using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using OpenMega.App.ViewModels;

namespace OpenMega.App.Views;

public partial class ProfilesView : UserControl
{
    public ProfilesView()
    {
        InitializeComponent();
        NameBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || DataContext is not ProfilesViewModel vm) return;
            vm.CommitName();
            Focus(); // back to controller navigation
            e.Handled = true;
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not ProfilesViewModel vm) return;
        vm.PickPhoto = PickPhotoAsync;
        vm.FocusNameBox = () => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    private async Task<string?> PickPhotoAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return null;
        var result = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a photo",
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.ImageAll],
        });
        return result.FirstOrDefault()?.TryGetLocalPath();
    }
}
