using CommunityToolkit.Mvvm.ComponentModel;
using OpenMega.Core.Artwork;
using OpenMega.Core.Systems;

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

    private bool LookUpOnce(long id) { lock (_lookedUp) return _lookedUp.Add(id); }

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

        var searchName = SearchName(game);
        ShowDetailText(g);
        ShowRating(g.Entry.Stats.Rating);

        // The description: looked up online once, then kept in the library.
        if (game.Description is null && !game.IsDemo && AllowLookups?.Invoke() == true && LookUpOnce(game.Id))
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
                    if (cts.IsCancellationRequested) { lock (_lookedUp) _lookedUp.Remove(game.Id); return; } // moved on: try again next time
                    failed = true; // offline or the site didn't answer: try again next time O-Mega starts
                }
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (failed) lock (_lookedUp) _lookedUp.Remove(game.Id); // stopping on it again tries again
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

    /// <summary>
    /// The name to look a game up by: its proper name from Open-Mega's game list when found there (its year is kept too),
    /// otherwise its title.
    /// </summary>
    private string SearchName(OpenMega.Core.Models.Game game)
    {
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
        return searchName;
    }

    /// <summary>Hacks, homebrew tests and multi-game carts: Wikipedia has no article, so the background lookup skips them.</summary>
    private static readonly System.Text.RegularExpressions.Regex Unlookable =
        new(@"hack|zzz_unk|\(pd\)|\bdemo\b|\(menu\)|\d+-in-1|\(bad (dump|chr)|\(proto", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private bool _sweeping;

    /// <summary>
    /// Looks up every game's description in the background, one game at a time (about one a second, so Wikipedia isn't
    /// flooded), while the Game pictures setting is on. Waits while <paramref name="busy"/> (a game is playing). Games the
    /// player stops on are still looked up straight away.
    /// </summary>
    public void StartDescriptionSweep(Func<bool> busy)
    {
        if (_sweeping) return;
        _sweeping = true;
        _ = Task.Run(async () =>
        {
            int found = 0, none = 0;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(20)); // let O-Mega start up first
                var games = await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => _entries.Select(e => e.Game)
                    .Where(g => g.Description is null && !g.IsDemo && !Unlookable.IsMatch(g.FilePath ?? g.Title))
                    .OrderBy(g => g.SystemId).ThenBy(g => g.Title).ToList());
                Log($"Descriptions: looking up {games.Count} games in the background");
                foreach (var game in games)
                {
                    while (busy() || AllowLookups?.Invoke() != true) await Task.Delay(TimeSpan.FromSeconds(5));
                    if (game.Description != null) continue;
                    lock (_lookedUp) if (!_lookedUp.Add(game.Id)) continue; // being looked up for the highlighted game
                    GameDescriptions.Found? result;
                    try { result = await _descriptions.FindAsync(SearchName(game), KnownSystems.Get(game.SystemId).Name, CancellationToken.None, game.Year); }
                    catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                    {
                        lock (_lookedUp) _lookedUp.Remove(game.Id);
                        await Task.Delay(TimeSpan.FromSeconds(20)); // offline, or Wikipedia wants a pause
                        continue;
                    }
                    var text = result?.Text ?? "";
                    if (text.Length > 0) found++; else none++;
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => SaveDescription(game, text, result?.Year));
                    await Task.Delay(TimeSpan.FromMilliseconds(300));
                }
                Log($"Descriptions: background lookup done, {found} found, {none} with no article");
            }
            catch (Exception e) { Log("Descriptions: background lookup stopped: " + e.Message); }
            finally { _sweeping = false; }
        });
    }

    /// <summary>Keeps a description in the library and on the game's tile (the library may have been reloaded since).</summary>
    private void SaveDescription(OpenMega.Core.Models.Game game, string text, int? year)
    {
        foreach (var g in _entries.Select(e => e.Game).Where(g => g.Id == game.Id).Append(game).Distinct())
        {
            g.Description ??= text;
            g.Year ??= year;
        }
        _library.SetGameInfo(game.Id, game.Description, game.Year);
        if (SelectedTile is GameTileViewModel t && t.Id == game.Id) ShowDetailText(t);
    }

    private static void Log(string line)
    {
        if (OperatingSystem.IsWindows()) OpenMega.Hardware.RemixLink.Log(line);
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
