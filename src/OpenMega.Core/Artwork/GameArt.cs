using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenMega.Core.Artwork;

public enum ArtKind { Titles, Snaps, Boxarts }

/// <summary>
/// Finds pictures of a game in the libretro-thumbnails collection (free, community-made, on GitHub),
/// matching by name, and keeps them in OpenMega's Artwork folder so each is downloaded once.
/// </summary>
public sealed partial class GameArt(string artworkRoot, HttpClient? http = null)
{
    /// <summary>OpenMega system id → libretro-thumbnails repository (owner libretro-thumbnails).</summary>
    public static readonly IReadOnlyDictionary<string, string> Repositories = new Dictionary<string, string>
    {
        ["nes"] = "Nintendo_-_Nintendo_Entertainment_System",
        ["snes"] = "Nintendo_-_Super_Nintendo_Entertainment_System",
        ["n64"] = "Nintendo_-_Nintendo_64",
        ["gb"] = "Nintendo_-_Game_Boy",
        ["gbc"] = "Nintendo_-_Game_Boy_Color",
        ["gba"] = "Nintendo_-_Game_Boy_Advance",
        ["genesis"] = "Sega_-_Mega_Drive_-_Genesis",
        ["segacd"] = "Sega_-_Mega-CD_-_Sega_CD",
        ["saturn"] = "Sega_-_Saturn",
        ["tg16"] = "NEC_-_PC_Engine_-_TurboGrafx_16",
        ["tgcd"] = "NEC_-_PC_Engine_CD_-_TurboGrafx-CD",
        ["ps1"] = "Sony_-_PlayStation",
        ["neogeo"] = "SNK_-_Neo_Geo",
        ["atari2600"] = "Atari_-_2600",
    };

    private static readonly HttpClient SharedHttp = CreateHttp();
    private readonly HttpClient _http = http ?? SharedHttp;

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("OpenMega/0.1");
        return h;
    }

    /// <summary>When false, only pictures already on this PC are found.</summary>
    public Func<bool> AllowDownload { get; init; } = () => true;

    private string SystemFolder(string systemId) => Path.Combine(artworkRoot, systemId);

    /// <summary>
    /// The picture's path on this PC, downloading it first if needed. Null if the system isn't
    /// covered, nothing matches, or there's no internet (a cached picture is still found offline).
    /// </summary>
    public async Task<string?> FindAsync(string systemId, string title, string? region, ArtKind kind, CancellationToken ct = default)
    {
        if (!Repositories.TryGetValue(systemId, out var repo)) return null;
        var folder = Path.Combine(SystemFolder(systemId), kind.ToString());
        var cached = Path.Combine(folder, Safe(title + (region != null ? $" ({region})" : "")) + ".png");
        if (File.Exists(cached)) return cached;
        if (!AllowDownload()) return null;

        var names = await ListAsync(systemId, repo, kind, ct);
        if (names is null || Best(title, region, names) is not { } name) return null;
        try
        {
            var bytes = await _http.GetByteArrayAsync(Url(repo, kind, name), ct);
            if (!IsPng(bytes) && bytes.Length < 512)
            {
                // A git link file: its text is the name of the real picture next to it.
                var target = Encoding.UTF8.GetString(bytes).Trim();
                if (target.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && !target.Contains('/'))
                    bytes = await _http.GetByteArrayAsync(Url(repo, kind, target[..^4]), ct);
            }
            if (!IsPng(bytes)) return null;
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(cached, bytes, ct);
            return cached;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { return null; }
    }

    private static string Url(string repo, ArtKind kind, string name) =>
        $"https://raw.githubusercontent.com/libretro-thumbnails/{repo}/master/Named_{kind}/{Uri.EscapeDataString(name)}.png";

    private static bool IsPng(byte[] b) => b.Length >= 8 && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G';

    /// <summary>Every picture name for a system and kind (cached for a week).</summary>
    private async Task<IReadOnlyList<string>?> ListAsync(string systemId, string repo, ArtKind kind, CancellationToken ct)
    {
        var index = Path.Combine(SystemFolder(systemId), "index.json");
        Dictionary<string, List<string>>? all = null;
        if (File.Exists(index) && File.GetLastWriteTimeUtc(index) > DateTime.UtcNow.AddDays(-7))
            try { all = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(await File.ReadAllTextAsync(index, ct)); } catch (JsonException) { }

        if (all is null)
        {
            try
            {
                using var doc = JsonDocument.Parse(await _http.GetStringAsync(
                    $"https://api.github.com/repos/libretro-thumbnails/{repo}/git/trees/master?recursive=1", ct));
                all = new();
                foreach (var e in doc.RootElement.GetProperty("tree").EnumerateArray())
                {
                    var path = e.GetProperty("path").GetString() ?? "";
                    var slash = path.IndexOf('/');
                    if (slash < 0 || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                    var dir = path[..slash].Replace("Named_", "");
                    if (!all.TryGetValue(dir, out var list)) all[dir] = list = [];
                    list.Add(path[(slash + 1)..^4]);
                }
                Directory.CreateDirectory(SystemFolder(systemId));
                await File.WriteAllTextAsync(index, JsonSerializer.Serialize(all), ct);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or IOException)
            {
                // Offline: use an old list if there is one.
                if (File.Exists(index))
                    try { all = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(await File.ReadAllTextAsync(index, ct)); } catch (JsonException) { }
            }
        }
        return all != null && all.TryGetValue(kind.ToString(), out var names) ? names : null;
    }

    // ───────────── name matching ─────────────

    /// <summary>Tags that mark a version other than the plain retail game.</summary>
    private static readonly string[] OddTags =
        ["demo", "kiosk", "beta", "proto", "debug", "sample", "gamecube", "virtual console", "hack", "pirate", "unl", "aftermarket", "collection", "switch online", "ique"];

    /// <summary>The best-matching name for a game title, or null if nothing is close enough.</summary>
    public static string? Best(string title, string? region, IEnumerable<string> names)
    {
        var want = Words(title);
        if (want.Count == 0) return null;
        string? best = null;
        var bestScore = 0.0;
        foreach (var name in names.Where(n => !n.Contains("SymbolicLink", StringComparison.OrdinalIgnoreCase)))
        {
            var paren = name.IndexOf(" (", StringComparison.Ordinal);
            var baseName = paren > 0 ? name[..paren] : name;
            var tags = paren > 0 ? name[paren..].ToLowerInvariant() : "";
            var have = Words(baseName);
            var matched = want.Count(have.Contains);
            if (matched == 0) continue;
            var score = (double)matched / want.Count - 0.04 * have.Count(w => !want.Contains(w));
            if (region != null && tags.Contains(region.ToLowerInvariant())) score += 0.1;
            if (OddTags.Any(tags.Contains)) score -= 0.3;
            if (tags.Contains("(rev")) score -= 0.01;
            if (score > bestScore) { bestScore = score; best = name; }
        }
        return bestScore >= 0.6 ? best : null;
    }

    private static readonly HashSet<string> Filler = ["the", "a", "an", "of", "and"];

    private static HashSet<string> Words(string s)
    {
        s = s.Replace("'", "").Replace("&", " and ");
        var folded = new StringBuilder();
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) folded.Append(char.ToLowerInvariant(ch));
        return NonWord().Split(folded.ToString()).Where(w => w.Length > 0 && !Filler.Contains(w)).ToHashSet();
    }

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonWord();

    private static string Safe(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s;
    }

    /// <summary>Region name in libretro's names, from the last letter of an N64 game code.</summary>
    public static string? N64Region(string? gameCode) => gameCode is { Length: 4 } ? gameCode[3] switch
    {
        'E' => "USA",
        'J' => "Japan",
        'P' or 'D' or 'F' or 'S' or 'I' or 'X' or 'Y' => "Europe",
        'U' => "Australia",
        _ => null,
    } : null;
}
