using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenMega.Core.Artwork;

/// <summary>
/// A short description of a game: the opening of its Wikipedia article (searched by the game's
/// title and system). Only the title and system name are sent. Results are stored in the library,
/// so each game is looked up once.
/// </summary>
public sealed partial class GameDescriptions(HttpClient? http = null)
{
    private readonly HttpClient _http = http ?? GameArt.Http;

    public sealed record Found(string Text, int? Year, string Article);

    /// <summary>The description, or null when no article about this game was found.</summary>
    public async Task<Found?> FindAsync(string title, string systemName, CancellationToken ct, int? year = null)
    {
        var plain = GameArt.FromFileTitle(title).Title;
        var words = GameDatabase.Words(plain).ToHashSet();
        if (words.Count == 0) return null;

        var search = "https://en.wikipedia.org/w/api.php?action=query&list=search&format=json&srlimit=6&srsearch="
                     + Uri.EscapeDataString($"{plain} {systemName} video game");
        using var results = JsonDocument.Parse(await _http.GetStringAsync(search, ct));
        if (!results.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("search", out var hits)) return null;

        var pages = new List<string>();
        foreach (var hit in hits.EnumerateArray())
        {
            var page = hit.GetProperty("title").GetString() ?? "";
            if (page.StartsWith("List of", StringComparison.OrdinalIgnoreCase)) continue;
            // The article must be about this game: its title has all the game's words (or most of the game's name, for long names).
            var pageWords = GameDatabase.Words(page).ToHashSet();
            if (pageWords.Count == 0 || !(words.IsSubsetOf(pageWords) || pageWords.IsSubsetOf(words) && pageWords.Count * 3 >= words.Count * 2)) continue;
            pages.Add(page);
        }
        // "GoldenEye 007 (2010 video game)" is a remake, not the 1997 game: articles titled with another year go last
        // (still used for ports, like the 1999 N64 Command & Conquer, whose article is titled 1995).
        // An article named exactly like the game comes before "Super Mario 64 DS".
        var ordered = pages.OrderBy(p => GameDatabase.Words(p).ToHashSet().SetEquals(words) ? 0 : 1)
            .ThenBy(p => year != null && Regex.Match(p, @"\((\d{4})[^)]*\)") is { Success: true } py && int.Parse(py.Groups[1].Value) != year ? 1 : 0).Take(4);

        Found? fallback = null;
        foreach (var page in ordered)
        {
            var summaryUrl = "https://en.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(page.Replace(' ', '_'));
            using var summary = JsonDocument.Parse(await _http.GetStringAsync(summaryUrl, ct));
            var root = summary.RootElement;
            if (root.TryGetProperty("type", out var type) && type.GetString() == "disambiguation") continue;
            if (!root.TryGetProperty("extract", out var ex) || ex.GetString() is not { Length: > 40 } extract) continue;
            if (!extract.Contains("game", StringComparison.OrdinalIgnoreCase)) continue;
            // Not the article about a whole series ("… is a real-time strategy video game franchise").
            var first = extract.Split(". ", 2)[0];
            if (first.Contains("franchise", StringComparison.OrdinalIgnoreCase) || first.Contains("series of", StringComparison.OrdinalIgnoreCase)) continue;
            var found = new Found(Shorten(extract), FirstYear(extract), page);
            // The article about this release mentions its system (or its year).
            if (extract.Contains(systemName, StringComparison.OrdinalIgnoreCase) || year != null && extract.Contains(year.ToString()!)) return found;
            fallback ??= found;
        }
        return fallback;
    }

    /// <summary>Whole sentences, up to about 420 characters.</summary>
    public static string Shorten(string text, int max = 420)
    {
        text = Regex.Replace(text, @"\s+", " ").Trim();
        if (text.Length <= max) return text;
        var cut = 0;
        foreach (Match m in SentenceEnd().Matches(text))
        {
            if (m.Index + 1 > max) break;
            cut = m.Index + 1;
        }
        return cut > 80 ? text[..cut] : text[..max].TrimEnd() + "…";
    }

    private static int? FirstYear(string text) =>
        YearPattern().Match(text) is { Success: true } m ? int.Parse(m.Value) : null;

    [GeneratedRegex(@"(?<=[a-z0-9\)])\.(?=\s+[A-Z])")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"\b(19[7-9]\d|20[0-2]\d)\b")]
    private static partial Regex YearPattern();
}
