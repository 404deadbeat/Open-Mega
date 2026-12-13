using CommunityToolkit.Mvvm.ComponentModel;
using OpenMega.Core.Artwork;

namespace OpenMega.App.ViewModels;

/// <summary>The highlighted game: its year, a short description, and the player's 1–5 star rating.</summary>
public partial class DashboardViewModel
{
    [ObservableProperty] public partial bool HasDetails { get; set; }
    [ObservableProperty] public partial string DetailTitle { get; set; } = "";
    /// <summary>"1998", or "" when the year isn't known.</summary>
    [ObservableProperty] public partial string DetailYear { get; set; } = "";
    [ObservableProperty] public partial string DetailDescription { get; set; } = "";
    /// <summary>"From Wikipedia" under a description found there.</summary>
    [ObservableProperty] public partial string DetailSource { get; set; } = "";
    /// <summary>The rating's filled and empty stars, e.g. "★★★★" and "★".</summary>
    [ObservableProperty] public partial string DetailStars { get; set; } = "";
    [ObservableProperty] public partial string DetailStarsEmpty { get; set; } = "★★★★★";
    [ObservableProperty] public partial string DetailRatingText { get; set; } = "Not rated";
    /// <summary>Games show their rating; systems don't.</summary>
    [ObservableProperty] public partial bool DetailHasRating { get; set; } = true;

    /// <summary>Finds one of RetroArch's game databases by file name, for release years (set by the main view model).</summary>
    public Func<string, string?>? GameDatabaseFile { get; set; }
    /// <summary>Whether O-Mega may look things up online (the Game pictures setting).</summary>
    public Func<bool>? AllowLookups { get; set; }

    private readonly GameDescriptions _descriptions = new();
    private readonly HashSet<long> _lookedUp = [];
    private CancellationTokenSource? _detailsCts;

    partial void OnSelectedTileChanged(TileViewModel? value) => UpdateDetails();

    internal void UpdateDetails()
    {
        _detailsCts?.Cancel();
        if (ShowSystemDetails()) return;
        if (SelectedTile is not GameTileViewModel g) { HasDetails = false; return; }
        DetailHasRating = true;
        var game = g.Entry.Game;
        HasDetails = true;
        DetailTitle = g.Title;

        // The game's proper name and year from RetroArch's own database, on this PC.
        var searchName = game.Title;
        if ((game.Year is null || game.Description is null) && GameDatabaseFile != null && GameArt.Repositories.TryGetValue(game.SystemId, out var repo)
            && GameDatabaseFile(repo.Replace('_', ' ') + ".rdb") is { } rdb)
        {
            var file = game.FilePath != null ? Path.GetFileNameWithoutExtension(game.FilePath) : game.Title;
            if (GameDatabase.Find(rdb, file, game.Title) is { } known)
            {
                searchName = GameDatabase.ReadableTitle(known.Name);
                if (game.Year is null && known.Year is { } year)
                {
                    game.Year = year;
                    _library.SetGameInfo(game.Id, game.Description, year);
                }
            }
        }
        ShowDetailText(g);
        ShowRating(g.Entry.Stats.Rating);

        // The description: looked up online once, then kept in the library.
        if (game.Description is null && !game.IsDemo && AllowLookups?.Invoke() == true && _lookedUp.Add(game.Id))
        {
            var cts = _detailsCts = new CancellationTokenSource();
            DetailDescription = "Looking up this game…";
            _ = Task.Run(async () =>
            {
                GameDescriptions.Found? found = null;
                var failed = false;
                try { await Task.Delay(350, cts.Token); /* only for the game the player stops on */ found = await _descriptions.FindAsync(searchName, g.SystemName, cts.Token, game.Year); }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    if (cts.IsCancellationRequested) { _lookedUp.Remove(game.Id); return; } // moved on: try again next time
                    failed = true; // offline or the site didn't answer: try again next time O-Mega starts
                }
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (failed) _lookedUp.Remove(game.Id); // stopping on it again tries again
                    else
                    {
                        game.Description = found?.Text ?? ""; // "" = looked, nothing found
                        game.Year ??= found?.Year;
                        _library.SetGameInfo(game.Id, game.Description, game.Year);
                    }
                    if (SelectedTile == g) ShowDetailText(g, failed);
                });
            }, cts.Token);
        }
    }

    private void ShowDetailText(GameTileViewModel g, bool failed = false)
    {
        var game = g.Entry.Game;
        DetailYear = game.Year?.ToString() ?? "";
        DetailDescription = game.Description is { Length: > 0 } d ? d
            : game.Description is null && AllowLookups?.Invoke() != true ? "No description yet. Turn on Game pictures in Settings to look games up online."
            : failed ? "Couldn't look this game up (no internet?)."
            : game.Description is null ? "Looking up this game…"
            : "No description found for this game.";
        DetailSource = game.Description is { Length: > 0 } ? "From Wikipedia" : "";
    }

    private void ShowRating(int? stars)
    {
        var n = stars ?? 0;
        DetailStars = new string('★', n);
        DetailStarsEmpty = new string('★', 5 - n);
        DetailRatingText = stars is null ? "Not rated" : $"{n} of 5";
    }

    /// <summary>Rates the highlighted game (1–5), or clears the rating (null).</summary>
    public void RateGame(int? stars)
    {
        if (SelectedTile is not GameTileViewModel g) return;
        _library.SetRating(_profile.Id, g.Id, stars);
        g.Entry.Stats.Rating = stars;
        g.Rating = stars;
        ShowRating(stars);
        ShowStatus(stars is null ? $"Cleared your rating of “{g.Title}”" : $"Rated “{g.Title}” {stars} star{(stars == 1 ? "" : "s")}");
    }
}
