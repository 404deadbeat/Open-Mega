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

    public ObservableCollection<FolderRowViewModel> Folders { get; } = [];
    /// <summary>0 = "Choose a folder", 1.. = the folder rows.</summary>
    [ObservableProperty] public partial int FocusIndex { get; set; }
    public bool IsChooseFocused => FocusIndex == 0;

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
        var keep = FocusIndex > 0 && FocusIndex <= Folders.Count ? Folders[FocusIndex - 1].Path : null;
        Folders.Clear();
        var games = library.GetLibrary(0).Select(e => e.Game.FilePath).OfType<string>().ToList();
        var excluded = library.GetExcludedFolders();
        foreach (var root in library.GetLibraryFolders())
        {
            Folders.Add(new FolderRowViewModel(root, root, games.Count(g => OpenMega.Data.SqliteLibraryRepository.IsUnder(g, root)), IsSub: false, IsExcluded: false));
            // Its subfolders with games in them, and the ones taken out.
            var subs = games.Where(g => OpenMega.Data.SqliteLibraryRepository.IsUnder(g, root))
                .Select(g => g[(root.TrimEnd('\\').Length + 1)..].Split('\\'))
                .Where(parts => parts.Length > 1)
                .GroupBy(parts => parts[0], StringComparer.OrdinalIgnoreCase)
                .Select(grp => (Path: Path.Combine(root, grp.Key), Count: grp.Count(), Excluded: false))
                .Concat(excluded.Where(x => OpenMega.Data.SqliteLibraryRepository.IsUnder(x, root)).Select(x => (Path: x, Count: 0, Excluded: true)))
                .OrderBy(s => s.Path, StringComparer.OrdinalIgnoreCase);
            foreach (var s in subs)
                Folders.Add(new FolderRowViewModel(s.Path, Path.GetRelativePath(root, s.Path), s.Count, IsSub: true, IsExcluded: s.Excluded));
        }
        var again = keep is null ? -1 : Folders.ToList().FindIndex(f => f.Path == keep);
        FocusIndex = again >= 0 ? again + 1 : Math.Min(FocusIndex, Folders.Count);
        UpdateFocus();
    }

    partial void OnFocusIndexChanged(int value) => UpdateFocus();

    private void UpdateFocus()
    {
        for (var i = 0; i < Folders.Count; i++) { Folders[i].IsFocused = i == FocusIndex - 1; if (!Folders[i].IsFocused) Folders[i].ConfirmRemove = false; }
        OnPropertyChanged(nameof(IsChooseFocused));
    }

    /// <summary>The game folder a row belongs to (itself, for a game folder).</summary>
    private string RootOf(FolderRowViewModel row) =>
        row.IsSub ? library.GetLibraryFolders().FirstOrDefault(r => OpenMega.Data.SqliteLibraryRepository.IsUnder(row.Path, r)) ?? row.Path : row.Path;

    [RelayCommand]
    private Task RescanRow(FolderRowViewModel row) => IsScanning ? Task.CompletedTask : ScanAsync(RootOf(row));

    /// <summary>Y on a folder: take it out (press twice), or bring back a subfolder taken out before.</summary>
    [RelayCommand]
    private async Task RemoveRow(FolderRowViewModel row)
    {
        if (IsScanning) return;
        FocusIndex = Folders.IndexOf(row) + 1;
        if (row.IsExcluded)
        {
            library.RestoreFolder(row.Path);
            await ScanAsync(RootOf(row));
            ResultText = $"Brought back {row.Name}. " + ResultText;
            return;
        }
        if (!row.ConfirmRemove)
        {
            row.ConfirmRemove = true;
            ResultText = $"Press Y again to take {row.Name} out of your library ({row.Count} game{(row.Count == 1 ? "" : "s")}). The files stay on your PC.";
            return;
        }
        var n = library.RemoveFolder(row.Path);
        ResultText = row.IsSub
            ? $"Took {row.Name} out: {n} game{(n == 1 ? "" : "s")} removed. Rescans will skip it; press Y on it to bring it back."
            : $"Removed the folder {row.Name}: {n} game{(n == 1 ? "" : "s")} removed. The files are still on your PC.";
        Refresh();
        LibraryChanged?.Invoke(0);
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
        if (await PickFolder() is { } path)
        {
            library.RestoreFolder(path); // chosen on purpose: no longer taken out
            await ScanAsync(path);
        }
    }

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
            case InputAction.Up when FocusIndex > 0: FocusIndex--; break;
            case InputAction.Down when FocusIndex < Folders.Count: FocusIndex++; break;
            // A: choose a folder, or rescan the focused one.
            case InputAction.Confirm when FocusIndex == 0: _ = ChooseFolder(); break;
            case InputAction.Confirm: _ = RescanRow(Folders[FocusIndex - 1]); break;
            // Y: take the focused folder out (or bring it back).
            case InputAction.Favorite when FocusIndex > 0: _ = RemoveRow(Folders[FocusIndex - 1]); break;
            // X: the disc in the Remix.
            case InputAction.Save: AddDisc(); break;
        }
    }
}

/// <summary>A game folder, or one of its subfolders, on the Add Games screen.</summary>
public partial class FolderRowViewModel(string path, string name, int count, bool IsSub, bool IsExcluded) : ObservableObject
{
    public string Path { get; } = path;
    public string Name { get; } = name;
    public int Count { get; } = count;
    public bool IsSub { get; } = IsSub;
    public bool IsExcluded { get; } = IsExcluded;
    public string Detail => IsExcluded ? "Taken out" : $"{Count:N0} game{(Count == 1 ? "" : "s")}";
    public string RemoveText => IsExcluded ? "Bring back" : ConfirmRemove ? "Press again" : "Remove";
    public Avalonia.Thickness Indent => IsSub ? new(28, 0, 0, 0) : new(0);
    [ObservableProperty] public partial bool IsFocused { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RemoveText))] public partial bool ConfirmRemove { get; set; }
}
