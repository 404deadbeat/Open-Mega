using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.Core.Models;

namespace OpenMega.App.ViewModels;

/// <summary>Y on a game: favourite it, take it out of the library, or delete its file.</summary>
public partial class DashboardViewModel
{
    public ObservableCollection<ChoiceViewModel> GameOptions { get; } = [];
    [ObservableProperty] public partial bool IsGameOptionsOpen { get; set; }
    [ObservableProperty] public partial string GameOptionsTitle { get; set; } = "";
    [ObservableProperty] public partial string? GameOptionsNote { get; set; }
    [ObservableProperty] public partial int GameOptionIndex { get; set; }
    [ObservableProperty] public partial string GameOptionsHint { get; set; } = "A choose · ↑↓ move · B back";

    private bool _confirmDelete;

    partial void OnGameOptionIndexChanged(int value)
    {
        for (var i = 0; i < GameOptions.Count; i++) GameOptions[i].IsFocused = i == value;
    }

    private void OpenGameOptions()
    {
        if (SelectedTile is not GameTileViewModel g) return;
        _optionsBack = null;
        GameOptionsHint = "A choose · ↑↓ move · B back";
        _confirmDelete = false;
        GameOptionsTitle = g.Title;
        GameOptionsNote = null;
        GameOptions.Clear();
        GameOptions.Add(new ChoiceViewModel(g.IsFavorite ? "Remove from Favorites" : "Add to Favorites", null, () => { CloseGameOptions(); ToggleFavorite(); }));
        GameOptions.Add(new ChoiceViewModel("Rate this game", g.Entry.Stats.Rating is { } r ? $"Your rating: {new string('\u2605', r)}{new string('\u2606', 5 - r)}" : "1 to 5 stars", () => OpenRating(g)));
        if (TileArt is { } art)
        {
            GameOptions.Add(new ChoiceViewModel("Find box art again", "Looks it up online once more", () => _ = FindArtAgain(g, art)));
            GameOptions.Add(new ChoiceViewModel("Choose box art from a file", "Any picture on this PC", () => _ = ChooseArt(g, art)));
            if (art.HasCustom(g.System.Id, g.Title))
                GameOptions.Add(new ChoiceViewModel("Remove my box art", "Go back to the picture found online", () => _ = SetArt(g, art.RemoveCustom(g.System.Id, g.Title), "Back to the online box art.")));
        }
        GameOptions.Add(new ChoiceViewModel("Remove from library", "The game file stays on this PC", () => RemoveGame(g, deleteFiles: false)));
        var files = GameFiles(g.Entry.Game.FilePath);
        if (files.Count > 0)
            GameOptions.Add(new ChoiceViewModel("Delete game", files.Count == 1 ? "File goes to the Recycle Bin" : $"{files.Count} files go to the Recycle Bin",
                () => DeleteGame(g)));
        GameOptions.Add(new ChoiceViewModel("Cancel", null, CloseGameOptions));
        GameOptionIndex = -1;
        GameOptionIndex = 0;
        IsGameOptionsOpen = true;
    }

    /// <summary>The star choices: 5 down to 1, and clearing the rating. B goes back to the game's options.</summary>
    private void OpenRating(GameTileViewModel g)
    {
        _optionsBack = OpenGameOptions;
        GameOptionsTitle = $"Rate {g.Title}";
        GameOptionsNote = null;
        GameOptionsHint = "A choose \u00b7 \u2191\u2193 move \u00b7 B back";
        GameOptions.Clear();
        for (var n = 5; n >= 1; n--)
        {
            var stars = n;
            GameOptions.Add(new ChoiceViewModel(new string('\u2605', n) + new string('\u2606', 5 - n), $"{n} star{(n == 1 ? "" : "s")}", () => { CloseGameOptions(); RateGame(stars); }));
        }
        if (g.Entry.Stats.Rating != null) GameOptions.Add(new ChoiceViewModel("Clear my rating", null, () => { CloseGameOptions(); RateGame(null); }));
        GameOptionIndex = -1;
        GameOptionIndex = Math.Max(0, 5 - (g.Entry.Stats.Rating ?? 3));
    }

    private void CloseGameOptions()
    {
        IsGameOptionsOpen = false;
        _stickyNote = null;
        _confirmDelete = false;
        _askingEject = false;
        _optionsBack = null;
    }

    [RelayCommand]
    private void PickGameOption(ChoiceViewModel choice)
    {
        GameOptionIndex = GameOptions.IndexOf(choice);
        choice.Choose();
    }

    private void GameOptionsInput(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up when GameOptionIndex > 0: GameOptionIndex--; _confirmDelete = false; GameOptionsNote = _stickyNote; break;
            case InputAction.Down when GameOptionIndex < GameOptions.Count - 1: GameOptionIndex++; _confirmDelete = false; GameOptionsNote = _stickyNote; break;
            case InputAction.Confirm when _askingEject && GameOptions.Count > 0: GameOptions[0].Choose(); break; // A = Yes
            case InputAction.Confirm when GameOptionIndex >= 0: GameOptions[GameOptionIndex].Choose(); break;
            case InputAction.Back or InputAction.Favorite when _setupCts != null: StopEmulatorSetup(); break; // downloading: B stops it
            case InputAction.Favorite when GameOptionIndex >= 0 && GameOptions[GameOptionIndex].Alternate is { } alternate: alternate(); break; // Y: the row's second action
            case InputAction.Back when _optionsBack is { } back: back(); break; // a sub-list: back to the Start screen
            case InputAction.Back or InputAction.Favorite: CloseGameOptions(); break;
            case InputAction.PreviousSection: GameOptionIndex = Math.Max(0, GameOptionIndex - 8); break;
            case InputAction.NextSection: GameOptionIndex = Math.Min(GameOptions.Count - 1, GameOptionIndex + 8); break;
        }
    }

    /// <summary>Ejects the disc in a drive ("E:"): null, or what went wrong (set by the main view model).</summary>
    public Func<string, string?>? EjectDisc { get; set; }

    private bool _askingEject;

    /// <summary>Y on the disc panel: are you sure? A = yes, B = no.</summary>
    private void AskEjectDisc()
    {
        if (_disc is not { } d || EjectDisc is null) return;
        _askingEject = true;
        if (_busyCts != null) { ShowStatus("Wait for the disc copy to finish, or press B on the panel to stop it."); return; }
        _confirmDelete = false;
        GameOptionsTitle = "Are you sure you want to eject the disc?";
        GameOptionsNote = null;
        GameOptionsHint = "A Yes · B No";
        GameOptions.Clear();
        GameOptions.Add(new ChoiceViewModel("Yes, eject it", "A", () =>
        {
            CloseGameOptions();
            var error = EjectDisc(d.Drive);
            ShowStatus(error ?? "Disc ejected");
        }));
        GameOptions.Add(new ChoiceViewModel("No", "B", CloseGameOptions));
        GameOptionIndex = -1;
        GameOptionIndex = 0;
        IsGameOptionsOpen = true;
    }

    /// <summary>Opens a file picker for a picture (set by the view).</summary>
    public Func<Task<string?>>? PickImage { get; set; }

    private async Task FindArtAgain(GameTileViewModel g, OpenMega.App.Services.TileArt art)
    {
        GameOptionsNote = "Looking for box art…";
        var bmp = await art.SearchAgain(g.System.Id, g.Title);
        if (bmp != null) { g.Picture = bmp; CloseGameOptions(); ShowStatus($"Found box art for “{g.Title}”"); }
        else GameOptionsNote = "No box art found online (or Game pictures is off in Settings). Choose a picture from a file instead.";
    }

    private async Task ChooseArt(GameTileViewModel g, OpenMega.App.Services.TileArt art)
    {
        if (PickImage is null || await PickImage() is not { } file) return;
        try { await SetArt(g, art.UseCustom(g.System.Id, g.Title, file), $"New box art for “{g.Title}”"); }
        catch (Exception ex) { GameOptionsNote = "Couldn't use that picture: " + ex.Message; }
    }

    private async Task SetArt(GameTileViewModel g, Task<Avalonia.Media.Imaging.Bitmap?> load, string done)
    {
        var bmp = await load;
        g.Picture = bmp;
        CloseGameOptions();
        ShowStatus(done);
    }

    private void DeleteGame(GameTileViewModel g)
    {
        // Two presses, so a game isn't deleted by accident.
        if (!_confirmDelete)
        {
            _confirmDelete = true;
            GameOptionsNote = "Press A again to delete. It goes to the Recycle Bin, so it can be put back from there.";
            return;
        }
        RemoveGame(g, deleteFiles: true);
    }

    private void RemoveGame(GameTileViewModel g, bool deleteFiles)
    {
        var files = deleteFiles ? GameFiles(g.Entry.Game.FilePath) : [];
        var failed = new List<string>();
        foreach (var f in files)
        {
            try
            {
                if (OperatingSystem.IsWindows())
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f,
                        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                failed.Add(Path.GetFileName(f));
            }
        }
        if (failed.Count > 0)
        {
            GameOptionsNote = $"Couldn't delete {string.Join(", ", failed)}. Is the game running, or the file open somewhere else?";
            _confirmDelete = false;
            return;
        }

        _library.RemoveGame(g.Id);
        CloseGameOptions();
        ReloadLibrary();
        ShowStatus(deleteFiles ? $"Deleted “{g.Title}” (it's in the Recycle Bin)" : $"Removed “{g.Title}” from your library");
    }

    /// <summary>The game's file plus the tracks a .cue, .gdi or .m3u points to: all of it goes when the game is deleted.</summary>
    private static List<string> GameFiles(string? path)
    {
        var files = new List<string>();
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return files;
        files.Add(path);
        var folder = Path.GetDirectoryName(path)!;
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            IEnumerable<string> parts = ext switch
            {
                ".cue" => File.ReadLines(path).Select(l => l.Trim())
                    .Where(l => l.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
                    .Select(l => l.Split('"') is { Length: >= 3 } q ? q[1] : l.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1) ?? ""),
                ".gdi" => File.ReadLines(path).Skip(1)
                    .Select(l => l.Contains('"') ? l.Split('"')[1] : l.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(4) ?? ""),
                ".m3u" => File.ReadLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')),
                _ => [],
            };
            foreach (var p in parts.Where(p => p.Length > 0))
            {
                var full = Path.GetFullPath(Path.Combine(folder, p));
                if (File.Exists(full) && !files.Contains(full, StringComparer.OrdinalIgnoreCase)) files.Add(full);
            }
        }
        catch (IOException) { }
        return files;
    }
}
