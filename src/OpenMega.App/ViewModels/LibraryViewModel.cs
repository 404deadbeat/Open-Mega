using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.Core.Hardware;
using OpenMega.Core.Library;
using OpenMega.Core.Models;
using OpenMega.Core.Services;

namespace OpenMega.App.ViewModels;

public partial class LibraryViewModel(ILibraryRepository library) : ViewModelBase, IInputHandler
{
    private CancellationTokenSource? _cts;
    private DiscInfo? _disc;

    public ObservableCollection<string> Folders { get; } = [];

    [ObservableProperty] public partial bool IsScanning { get; set; }
    [ObservableProperty] public partial string ProgressText { get; set; } = "";
    [ObservableProperty] public partial string ResultText { get; set; } = "";
    [ObservableProperty] public partial bool HasDisc { get; set; }
    [ObservableProperty] public partial bool CanAddDisc { get; set; }
    [ObservableProperty] public partial string DiscText { get; set; } = "No disc in the Remix drive.";

    public event Action? BackRequested;
    /// <summary>Raised after games were added; the argument is how many.</summary>
    public event Action<int>? LibraryChanged;
    /// <summary>The view supplies a folder picker (needs the window).</summary>
    public Func<Task<string?>>? PickFolder { get; set; }

    public void Refresh()
    {
        Folders.Clear();
        foreach (var f in library.GetLibraryFolders()) Folders.Add(f);
    }

    public void UpdateHardware(IReadOnlyList<HardwareSnapshot> snaps)
    {
        _disc = snaps.FirstOrDefault(s => s.ExtensionId == "remix")?.Disc;
        HasDisc = _disc != null;
        CanAddDisc = _disc?.SystemId != null;
        DiscText = _disc switch
        {
            null => "No disc in the Remix drive.",
            { SystemId: null } d => $"{d.Title ?? d.VolumeLabel ?? "Disc"} · {d.SystemName}. Not a supported game disc.",
            var d => $"{d.Title ?? d.VolumeLabel} · {d.SystemName}{(d.ProductCode is { } p ? " · " + p : "")}",
        };
    }

    [RelayCommand]
    private async Task ChooseFolder()
    {
        if (IsScanning || PickFolder is null) return;
        if (await PickFolder() is { } path) await ScanAsync(path);
    }

    [RelayCommand]
    private Task Rescan(string path) => IsScanning ? Task.CompletedTask : ScanAsync(path);

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    public async Task ScanAsync(string path)
    {
        IsScanning = true;
        ResultText = "";
        ProgressText = "Starting…";
        _cts = new CancellationTokenSource();
        var progress = new Progress<ScanProgress>(p =>
            ProgressText = $"{p.FilesSeen:N0} files checked · {p.GamesFound:N0} games found\n{p.CurrentFolder}");
        try
        {
            var result = await Task.Run(() => LibraryScanner.Scan(path, progress, _cts.Token));
            var added = await Task.Run(() =>
            {
                var n = library.AddGames(result.Games);
                if (n > 0) library.RemoveDemoGames();
                library.AddLibraryFolder(path);
                return n;
            });
            ResultText =
                $"Added {added:N0} new game{(added == 1 ? "" : "s")} from {result.FilesSeen:N0} files.\n" +
                $"Skipped {result.DuplicatesSkipped:N0} extra copies, {result.BadDumpsSkipped:N0} bad dumps/hacks" +
                (result.Games.Count - added > 0 ? $", {result.Games.Count - added:N0} already in your library" : "") + ".";
            Refresh();
            if (added > 0) LibraryChanged?.Invoke(added);
        }
        catch (OperationCanceledException) { ResultText = "Scan cancelled. Nothing was added."; }
        catch (Exception ex) { ResultText = "Scan failed: " + ex.Message; }
        finally { IsScanning = false; ProgressText = ""; }
    }

    [RelayCommand]
    private void AddDisc()
    {
        if (_disc is not { SystemId: { } sys } d) return;
        var id = d.ProductCode ?? d.Title ?? d.VolumeLabel ?? "disc";
        var added = library.AddGames([new Game
        {
            Title = d.Title ?? d.VolumeLabel ?? "Untitled disc",
            SystemId = sys,
            FilePath = $"remix-disc://{sys}/{id}",
            Description = $"Physical disc · {d.SystemName}{(d.ProductCode is { } p ? " · " + p : "")}. Plays from the Remix drive once emulator integration lands.",
        }]);
        if (added > 0) library.RemoveDemoGames();
        ResultText = added > 0 ? $"Added “{d.Title}” from the Remix drive." : $"“{d.Title}” is already in your library.";
        if (added > 0) LibraryChanged?.Invoke(added);
    }

    public void HandleInput(InputAction action)
    {
        switch (action)
        {
            case InputAction.Back:
                if (IsScanning) _cts?.Cancel(); else BackRequested?.Invoke();
                break;
            case InputAction.Confirm:
                _ = ChooseFolder();
                break;
            case InputAction.Favorite or InputAction.Save:
                AddDisc();
                break;
        }
    }
}
