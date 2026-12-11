using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenMega.App.ViewModels;

namespace OpenMega.App.Views;

public partial class EmulatorsView : UserControl
{
    public EmulatorsView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is EmulatorsViewModel vm) vm.PickProgram = PickProgramAsync;
    }

    private async Task<string?> PickProgramAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return null;
        var result = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose an emulator program",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Programs") { Patterns = ["*.exe", "*.bat", "*.cmd"] }, FilePickerFileTypes.All],
        });
        return result.FirstOrDefault()?.TryGetLocalPath();
    }
}
