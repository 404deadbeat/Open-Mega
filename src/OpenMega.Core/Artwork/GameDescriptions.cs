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
        var names = SearchNames(GameArt.FromFileTitle(title).Title);
        for (var i = 0; i < names.Count; i++)
            // Shorter names ("WinBack" for "WinBack - Covert Operations") only count when the article mentions the system or year.
            if (await FindOneAsync(names[i], systemName, ct, year, strict: i > 0) is { } found) return found;
        return null;
    }

    /// <summary>
    /// The names to search for, best first: the name itself, then without a list number ("004 Pokemon - Crystal Version"),
    /// a version ("Phantasy Star Online Ver. 2"), or its subtitle ("WinBack - Covert Operations" → "WinBack").
    /// </summary>
    public static IReadOnlyList<string> SearchNames(string plain)
    {
        var names = new List<string> { plain };
        var bare = Regex.Replace(plain, @"^\d{1,4}\s*[-.]?\s+(?=\p{L})", "");       // "004 Pokemon" → "Pokemon" (not "1942")
        bare = Regex.Replace(bare, @"\s+(ver\.?|version|v)\s*\d[\w.]*$", "", RegexOptions.IgnoreCase).Trim();
        names.Add(bare);
        foreach (var sep in new[] { " - ", ": " })
            if (bare.IndexOf(sep, StringComparison.Ordinal) is > 0 and var at && GameDatabase.Words(bare[..at]).Count > 0)
                names.Add(bare[..at].Trim());
        return names.Where(n => GameDatabase.Words(n).Count > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task<Found?> FindOneAsync(string plain, string systemName, CancellationToken ct, int? year, bool strict)
    {
        var words = GameDatabase.Words(plain).ToHashSet();
        if (words.Count == 0) return null;

        // One request: the search's best 6 articles with the opening of each (and whether it's a disambiguation page).
        var search = "https://en.wikipedia.org/w/api.php?action=query&format=json&formatversion=2&redirects=1"
                     + "&generator=search&gsrlimit=6&prop=extracts%7Cpageprops&exintro=1&explaintext=1&exlimit=max&ppprop=disambiguation&gsrsearch="
                     + Uri.EscapeDataString($"{plain} {systemName} video game");
        using var results = JsonDocument.Parse(await GetAsync(search, ct));
        if (!results.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("pages", out var hits)) return null;

        var pages = new List<(string Title, string Extract, int Rank)>();
        foreach (var hit in hits.EnumerateArray())
        {
            var page = hit.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            if (page.StartsWith("List of", StringComparison.OrdinalIgnoreCase)) continue;
            if (hit.TryGetProperty("pageprops", out var props) && props.TryGetProperty("disambiguation", out _)) continue;
            // The article must be about this game: its title has all the game's words (or most of the game's name, for long names).
            var pageWords = GameDatabase.Words(page).ToHashSet();
            if (pageWords.Count == 0 || !(words.IsSubsetOf(pageWords) || pageWords.IsSubsetOf(words) && pageWords.Count * 3 >= words.Count * 2)) continue;
            var extract = hit.TryGetProperty("extract", out var ex) ? ex.GetString() ?? "" : "";
            var rank = hit.TryGetProperty("index", out var ix) && ix.TryGetInt32(out var i) ? i : 99;
            pages.Add((page, extract, rank));
        }
        // "GoldenEye 007 (2010 video game)" is a remake, not the 1997 game: articles titled with another year go last
        // (still used for ports, like the 1999 N64 Command & Conquer, whose article is titled 1995).
        // An article named exactly like the game comes before "Super Mario 64 DS".
        var ordered = pages.OrderBy(p => GameDatabase.Words(p.Title).ToHashSet().SetEquals(words) ? 0 : 1)
            .ThenBy(p => year != null && Regex.Match(p.Title, @"\((\d{4})[^)]*\)") is { Success: true } py && int.Parse(py.Groups[1].Value) != year ? 1 : 0)
            .ThenBy(p => p.Rank).Take(4);

        Found? fallback = null;
        foreach (var (page, lead, _) in ordered)
        {
            // The article's first paragraph, as Wikipedia's page summaries give it.
            var extract = lead.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
            if (extract.Length <= 40 || !extract.Contains("game", StringComparison.OrdinalIgnoreCase)) continue;
            // Not the article about a whole series ("… is a real-time strategy video game franchise").
            var first = extract.Split(". ", 2)[0];
            if (first.Contains("franchise", StringComparison.OrdinalIgnoreCase) || first.Contains("series of", StringComparison.OrdinalIgnoreCase)) continue;
            var found = new Found(Shorten(extract), FirstYear(extract), page);
            // The article about this release mentions its system (or its year).
            if (lead.Contains(systemName, StringComparison.OrdinalIgnoreCase) || year != null && lead.Contains(year.ToString()!)) return found;
            if (!strict) fallback ??= found;
        }
        return fallback;
    }


    /// <summary>A page from Wikipedia. When it asks to slow down ("too many requests"), waits as long as it says (up to 10 s) and tries again, twice.</summary>
    private async Task<string> GetAsync(string url, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var response = await _http.GetAsync(url, ct);
            if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests && attempt < 2)
            {
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(3 * (attempt + 1));
                await Task.Delay(wait > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : wait, ct);
                continue;
            }
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(ct);
        }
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
