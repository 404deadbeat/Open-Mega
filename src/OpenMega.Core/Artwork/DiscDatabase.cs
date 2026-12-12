using System.Text.RegularExpressions;

namespace OpenMega.Core.Artwork;

/// <summary>One disc from redump's list: its full name and the size and CRC-32 of each track file.</summary>
public sealed record DiscEntry(string Name, string? Region, IReadOnlyList<(string File, long Size, uint Crc)> Tracks)
{
    public long TotalSize => Tracks.Sum(t => t.Size);
}

/// <summary>
/// Names game discs from their product code (e.g. SLUS-00854 → "Jade Cocoon - Story of the
/// Tamamayu (USA)") using the redump lists in libretro-database, and gives the sizes and
/// checksums a perfect copy has. The list is downloaded once (when game pictures are on)
/// and kept in Artwork/&lt;system&gt;/discs.dat.
/// </summary>
public sealed partial class DiscDatabase(string artworkRoot, HttpClient http)
{
    private static readonly Dictionary<string, string> Lists = new()
    {
        ["ps1"] = "Sony - PlayStation",
        ["saturn"] = "Sega - Saturn",
        ["segacd"] = "Sega - Mega-CD - Sega CD",
        ["dreamcast"] = "Sega - Dreamcast",
    };

    private readonly Dictionary<string, Dictionary<string, DiscEntry>> _loaded = [];
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Func<bool> AllowDownload { get; init; } = () => true;

    /// <summary>The disc with this product code, or null if unknown (or the list can't be had).</summary>
    public async Task<DiscEntry?> FindAsync(string systemId, string? productCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(productCode) || !Lists.ContainsKey(systemId)) return null;
        var map = await LoadAsync(systemId, ct);
        if (map is null) return null;
        var code = Normalize(productCode);
        if (map.TryGetValue(code, out var e)) return e;
        // US Dreamcast discs: the disc says "MK-51100", the list just "51100".
        return code.StartsWith("MK-") && map.TryGetValue(code[3..], out e) ? e : null;
    }

    private async Task<Dictionary<string, DiscEntry>?> LoadAsync(string systemId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_loaded.TryGetValue(systemId, out var done)) return done;
            var path = Path.Combine(artworkRoot, systemId, "discs.dat");
            var stale = !File.Exists(path) || File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-30);
            if (stale && AllowDownload())
            {
                try
                {
                    var url = "https://raw.githubusercontent.com/libretro/libretro-database/master/metadat/redump/"
                              + Uri.EscapeDataString(Lists[systemId]) + ".dat";
                    var text = await http.GetStringAsync(url, ct);
                    if (text.Contains("game ("))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        await File.WriteAllTextAsync(path, text, ct);
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { /* use what's there */ }
            }
            if (!File.Exists(path)) return null;
            var map = Parse(await File.ReadAllTextAsync(path, ct));
            _loaded[systemId] = map;
            return map;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Reads a clrmamepro-style list into product code → disc.</summary>
    public static Dictionary<string, DiscEntry> Parse(string dat)
    {
        var map = new Dictionary<string, DiscEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (Match g in GameBlock().Matches(dat))
        {
            var body = g.Groups[1].Value;
            var name = Field(body, "name");
            if (name is null) continue;
            var tracks = RomLine().Matches(body)
                .Select(m => (m.Groups["file"].Value, long.Parse(m.Groups["size"].Value), Convert.ToUInt32(m.Groups["crc"].Value, 16)))
                .Where(t => t.Item1.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var entry = new DiscEntry(name, Field(body, "region"), tracks);
            var serials = Field(body, "serial");
            if (serials is null) continue;
            foreach (var s in serials.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                map.TryAdd(Normalize(s), entry);
        }
        return map;
    }

    /// <summary>"SLUS_008.54", "slus-00854" and "SLUS-00854" are the same code.</summary>
    public static string Normalize(string code) =>
        code.Trim().ToUpperInvariant().Replace('_', '-').Replace(".", "").Replace(" ", "-");

    private static string? Field(string body, string key) =>
        Regex.Match(body, $@"^\s*{key} ""([^""]*)""", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"^game \((.*?)^\)", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex GameBlock();

    [GeneratedRegex(@"rom \( name ""(?<file>[^""]+)"" size (?<size>\d+) crc (?<crc>[0-9A-Fa-f]{8})")]
    private static partial Regex RomLine();
}
