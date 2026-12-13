using System.Text.RegularExpressions;
using System.Text;

namespace OpenMega.Core.Artwork;

/// <summary>
/// Open-Mega's own game lists (GameLists\*.tsv.gz, built into the app from libretro-database) for
/// game code ("serial") or cartridge CRC → the game's proper name and year. Cartridge labels are often
/// vague ("THE LEGEND OF ZELDA" is Ocarina of Time); the code says exactly which game it is.
/// A list is named like RetroArch's database file ("Nintendo - Nintendo 64" or "Nintendo - Nintendo 64.rdb");
/// a full path to a RetroArch .rdb file is read too, for lists Open-Mega doesn't have.
/// </summary>
public static class GameDatabase
{
    private static readonly Dictionary<string, Dictionary<string, string>> Cache = [];
    private static readonly string[] OddTags = ["beta", "proto", "demo", "kiosk", "debug", "sample", "hack", "pirate", "unl", "virtual console", "gamecube", "switch online", "ique"];

    /// <summary>One game in a list: its name, year (0 when not known), game code and CRC-32 (8 hex digits).</summary>
    public sealed record Entry(string Name, int Year, string? Serial, string? Crc);

    /// <summary>Whether Open-Mega has its own list by this name ("Nintendo - Nintendo 64").</summary>
    public static bool HasList(string list)
    {
        using var s = OpenList(list);
        return s != null;
    }

    private static Stream? OpenList(string source) =>
        typeof(GameDatabase).Assembly.GetManifestResourceStream("GameLists/" + ListName(source) + ".tsv.gz");

    private static string ListName(string source)
    {
        var name = Path.GetFileName(source);
        return name.EndsWith(".rdb", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    /// <summary>The games in a list: Open-Mega's own when it has one, otherwise the RetroArch .rdb file at that path.</summary>
    public static IEnumerable<Entry> Entries(string source)
    {
        if (OpenList(source) is { } s)
        {
            using var reader = new StreamReader(new System.IO.Compression.GZipStream(s, System.IO.Compression.CompressionMode.Decompress), Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                var f = line.Split('\t');
                if (f.Length < 4 || f[0].Length == 0) continue;
                yield return new Entry(f[0], int.TryParse(f[1], out var y) ? y : 0, f[2].Length > 0 ? f[2] : null, f[3].Length > 0 ? f[3] : null);
            }
            yield break;
        }
        if (source.EndsWith(".rdb", StringComparison.OrdinalIgnoreCase) && File.Exists(source))
            foreach (var e in ReadRdb(source)) yield return e;
    }

    /// <summary>Reads a RetroArch database file (used to build Open-Mega's own lists).</summary>
    public static IEnumerable<Entry> ReadRdb(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        if (Encoding.ASCII.GetString(r.ReadBytes(8)) != "RARCHDB\0") throw new InvalidDataException("not a RetroArch database");
        r.ReadBytes(8); // where the metadata is
        while (r.BaseStream.Position < r.BaseStream.Length)
        {
            if (ReadValue(r) is not Dictionary<string, object?> entry) break; // the list ends with nil
            if (entry.GetValueOrDefault("name") is not string name || name.Length == 0) continue;
            // The code is stored as raw bytes in some databases, as text in others.
            var serial = entry.GetValueOrDefault("serial") switch { string s => s, byte[] bytes => Encoding.ASCII.GetString(bytes), _ => null };
            // The CRC is stored as 4 bytes, most significant first.
            var crc = entry.GetValueOrDefault("crc") is byte[] { Length: 4 } c ? Convert.ToHexString(c) : null;
            var year = entry.GetValueOrDefault("releaseyear") is long y && y is >= 1970 and <= 2100 ? (int)y : 0;
            yield return new Entry(name, year, string.IsNullOrWhiteSpace(serial) ? null : serial.Trim(), crc);
        }
    }

    /// <summary>
    /// For a saved N64 cartridge ("Starfox64 (NFXE).z64") still named after its label: the game's proper name from its
    /// code ("Star Fox 64"), or null when the name was already changed, or the code isn't known.
    /// </summary>
    public static string? CartridgeTitle(string rdbPath, string filePath, string title)
    {
        var m = Regex.Match(Path.GetFileNameWithoutExtension(filePath), @"^(.*?)\s*\(([A-Z][A-Z0-9]{3})\)$");
        if (!m.Success || !string.Equals(m.Groups[1].Value.Trim(), title.Trim(), StringComparison.OrdinalIgnoreCase)) return null;
        if (NameForCode(rdbPath, m.Groups[2].Value) is not { } name) return null;
        var better = ReadableTitle(name);
        return better.Equals(title, StringComparison.Ordinal) ? null : better;
    }

    /// <summary>
    /// The game's name for a game code ("CZLE" or "NZSE"), e.g. "Legend of Zelda, The - Ocarina of Time (USA)", or null.
    /// A 4-letter code whose last letter (the region) isn't listed finds the same game from another region
    /// (USA first, then Europe, then Japan), so the name and box art are still right.
    /// </summary>
    public static string? NameForCode(string rdbPath, string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        code = code.Trim().ToUpperInvariant();
        if (Lookup(rdbPath, false, code) is { } exact) return exact;
        if (code.Length != 4) return null;
        foreach (var region in "EPJDFIS")
            if (region != code[3] && Lookup(rdbPath, false, code[..3] + region) is { } other) return other;
        return null;
    }

    /// <summary>The game's name for the CRC-32 of a whole cartridge copy, e.g. "Legend of Zelda, The - Oracle of Ages (USA)", or null.</summary>
    public static string? NameForCrc(string rdbPath, uint crc) => Lookup(rdbPath, true, crc.ToString("X8"));

    private static string? Lookup(string rdbPath, bool byCrc, string key)
    {
        Dictionary<string, string> map;
        var cacheKey = (byCrc ? "crc|" : "code|") + rdbPath;
        lock (Cache)
        {
            if (!Cache.TryGetValue(cacheKey, out map!))
            {
                try { map = Load(rdbPath, byCrc); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException) { map = []; }
                Cache[cacheKey] = map;
            }
        }
        return map.GetValueOrDefault(key);
    }

    private sealed record Known(string Name, int Year, string[] Words);
    private static readonly Dictionary<string, (Dictionary<string, Known> ByKey, List<Known> All)> Years = [];

    /// <summary>
    /// A game in the database: its proper name and the year it came out ("releaseyear", 0 when not given).
    /// Found by the file name ("Super Mario Kart (USA)"), an N64 game code in it ("(NZSE)"), the same words
    /// in any order, or, for names of two words or more, the shortest database name holding all of them.
    /// </summary>
    public static (string Name, int? Year)? Find(string rdbPath, string fileName, string title)
    {
        (Dictionary<string, Known> ByKey, List<Known> All) db;
        lock (Years)
        {
            if (!Years.TryGetValue(rdbPath, out db))
            {
                try { db = LoadYears(rdbPath); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException) { db = ([], []); }
                Years[rdbPath] = db;
            }
        }
        Known? k = null;
        if (Regex.Match(fileName, @"\(([A-Z0-9]{4})\)") is { Success: true } code && NameForCode(rdbPath, code.Groups[1].Value) is { } byCode)
            db.ByKey.TryGetValue(byCode, out k);
        k ??= db.ByKey.GetValueOrDefault(fileName) ?? db.ByKey.GetValueOrDefault(MatchKey(fileName)) ?? db.ByKey.GetValueOrDefault(MatchKey(title));
        if (k is null)
        {
            var words = Words(title);
            if (words.Count >= 2)
                k = db.All.Where(e => words.All(e.Words.Contains)).OrderBy(e => e.Words.Length).ThenBy(e => e.Year == 0).FirstOrDefault();
        }
        return k is null ? null : (k.Name, k.Year > 0 ? k.Year : null);
    }

    /// <summary>
    /// The words of a game's name without tags, articles and punctuation, sorted, so "Legend of Zelda, The - Oracle of Ages (USA)"
    /// and "The Legend of Zelda: Oracle of Ages" match, and so do "007 - GoldenEye" and "GoldenEye 007".
    /// </summary>
    public static string MatchKey(string name) => string.Join(" ", Words(name).Order(StringComparer.Ordinal));

    /// <summary>The words of a name: lower case, without "(USA)"-style tags or "the", "a", "an".</summary>
    public static IReadOnlyList<string> Words(string name)
    {
        var t = Regex.Replace(name, @"\s*[\(\[].*?[\)\]]", "").ToLowerInvariant().Replace("'", "").Replace("’", "").Replace("&", " and ");
        // "Pokémon" and "Pokemon" are the same word.
        t = new string(t.Normalize(NormalizationForm.FormD).Where(ch => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
        return Regex.Split(t, @"[^\p{L}\p{N}]+").Where(w => w.Length > 0 && w is not ("the" or "a" or "an")).ToList();
    }

    private static (Dictionary<string, Known>, List<Known>) LoadYears(string path)
    {
        var map = new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase);
        var all = new List<Known>();
        foreach (var e in Entries(path))
        {
            var (name, year) = (e.Name, e.Year);
            var lower = name.ToLowerInvariant();
            if (OddTags.Any(lower.Contains)) continue; // betas, demos, hacks
            var known = new Known(name, year, [.. Words(name)]);
            all.Add(known);
            // the same name can be listed more than once (other prints); keep the one with a year
            if (!map.TryGetValue(name, out var same) || same.Year == 0 && year > 0) map[name] = known;
            var key = MatchKey(name);
            // one entry per set of words: the one with a year, the earliest release
            if (!map.TryGetValue(key, out var old) || old.Year == 0 && year > 0 || year > 0 && year < old.Year) map[key] = known;
        }
        return (map, all);
    }

    /// <summary>"Legend of Zelda, The - Ocarina of Time (USA)" → "The Legend of Zelda - Ocarina of Time".</summary>
    public static string ReadableTitle(string name)
    {
        var title = GameArt.FromFileTitle(name).Title;
        var dash = title.IndexOf(" - ", StringComparison.Ordinal);
        var head = dash > 0 ? title[..dash] : title;
        var tail = dash > 0 ? title[dash..] : "";
        foreach (var article in new[] { ", The", ", A", ", An" })
            if (head.EndsWith(article, StringComparison.Ordinal))
                head = article[2..] + " " + head[..^article.Length];
        return head + tail;
    }

    private static Dictionary<string, string> Load(string path, bool byCrc)
    {
        var found = new Dictionary<string, (string Name, int Score)>();
        foreach (var e in Entries(path))
        {
            var name = e.Name;
            string code;
            if (byCrc)
            {
                if (e.Crc is not { Length: 8 } crc) continue;
                code = crc.ToUpperInvariant();
            }
            else
            {
                if (e.Serial is not { } serial) continue;
                // "NUS-CZLE-USA" and "CZLE" are the same game code.
                var parts = serial.Split('-');
                code = (parts.Length == 3 && parts[1].Length == 4 ? parts[1] : serial).ToUpperInvariant();
            }
            var lower = name.ToLowerInvariant();
            var score = (OddTags.Any(lower.Contains) ? 100 : 0) + (lower.Contains("(rev") ? 10 : 0) + name.Length / 20;
            if (!found.TryGetValue(code, out var old) || score < old.Score) found[code] = (name, score);
        }
        return found.ToDictionary(kv => kv.Key, kv => kv.Value.Name);
    }

    // A small MessagePack reader: enough for RetroArch's database entries.
    private static object? ReadValue(BinaryReader r)
    {
        var b = r.ReadByte();
        switch (b)
        {
            case <= 0x7F: return (long)b;
            case >= 0x80 and <= 0x8F: return ReadMap(r, b & 0x0F);
            case >= 0x90 and <= 0x9F: return ReadArray(r, b & 0x0F);
            case >= 0xA0 and <= 0xBF: return ReadString(r, b & 0x1F);
            case >= 0xE0: return (long)(sbyte)b;
        }
        return b switch
        {
            0xC0 => null,
            0xC2 => false,
            0xC3 => true,
            0xC4 => r.ReadBytes(r.ReadByte()),
            0xC5 => r.ReadBytes(BE16(r)),
            0xC6 => r.ReadBytes((int)BE32(r)),
            0xCC => (long)r.ReadByte(),
            0xCD => (long)BE16(r),
            0xCE => (long)BE32(r),
            0xCF => (long)((ulong)BE32(r) << 32 | BE32(r)),
            0xD0 => (long)(sbyte)r.ReadByte(),
            0xD1 => (long)(short)BE16(r),
            0xD2 => (long)(int)BE32(r),
            0xD3 => (long)((ulong)BE32(r) << 32 | BE32(r)),
            0xD9 => ReadString(r, r.ReadByte()),
            0xDA => ReadString(r, BE16(r)),
            0xDB => ReadString(r, (int)BE32(r)),
            0xDC => ReadArray(r, BE16(r)),
            0xDD => ReadArray(r, (int)BE32(r)),
            0xDE => ReadMap(r, BE16(r)),
            0xDF => ReadMap(r, (int)BE32(r)),
            _ => throw new InvalidDataException($"unexpected MessagePack byte {b:X2}"),
        };
    }

    private static Dictionary<string, object?> ReadMap(BinaryReader r, int count)
    {
        var map = new Dictionary<string, object?>(count);
        for (var i = 0; i < count; i++)
        {
            var key = ReadValue(r)?.ToString() ?? "";
            map[key] = ReadValue(r);
        }
        return map;
    }

    private static object?[] ReadArray(BinaryReader r, int count)
    {
        var a = new object?[count];
        for (var i = 0; i < count; i++) a[i] = ReadValue(r);
        return a;
    }

    private static string ReadString(BinaryReader r, int length) => Encoding.UTF8.GetString(r.ReadBytes(length));
    private static ushort BE16(BinaryReader r) { var b = r.ReadBytes(2); return (ushort)(b[0] << 8 | b[1]); }
    private static uint BE32(BinaryReader r) { var b = r.ReadBytes(4); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
}
