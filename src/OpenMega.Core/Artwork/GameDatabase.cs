using System.Text;

namespace OpenMega.Core.Artwork;

/// <summary>
/// Reads RetroArch's own game database files (database\rdb\*.rdb, shipped with RetroArch) for
/// one thing: game code ("serial") → the game's proper name. Cartridge labels are often vague
/// ("THE LEGEND OF ZELDA" is Ocarina of Time); the code says exactly which game it is.
/// </summary>
public static class GameDatabase
{
    private static readonly Dictionary<string, Dictionary<string, string>> Cache = [];
    private static readonly string[] OddTags = ["beta", "proto", "demo", "kiosk", "debug", "sample", "hack", "pirate", "unl", "virtual console", "gamecube", "switch online", "ique"];

    /// <summary>The game's name for an N64 game code ("CZLE" or "NZSE"), e.g. "Legend of Zelda, The - Ocarina of Time (USA)", or null.</summary>
    public static string? NameForCode(string rdbPath, string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : Lookup(rdbPath, false, code.Trim().ToUpperInvariant());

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
        if (!File.Exists(path)) return [];
        using var r = new BinaryReader(File.OpenRead(path));
        if (Encoding.ASCII.GetString(r.ReadBytes(8)) != "RARCHDB\0") throw new InvalidDataException("not a RetroArch database");
        r.ReadBytes(8); // where the metadata is
        while (r.BaseStream.Position < r.BaseStream.Length)
        {
            if (ReadValue(r) is not Dictionary<string, object?> entry) break; // the list ends with nil
            if (entry.GetValueOrDefault("name") is not string name) continue;
            string code;
            if (byCrc)
            {
                // The CRC is stored as 4 bytes, most significant first.
                if (entry.GetValueOrDefault("crc") is not byte[] { Length: 4 } c) continue;
                code = Convert.ToHexString(c);
            }
            else
            {
            // The code is stored as raw bytes in some databases, as text in others.
            var serial = entry.GetValueOrDefault("serial") switch { string s => s, byte[] bytes => Encoding.ASCII.GetString(bytes), _ => null };
            if (string.IsNullOrWhiteSpace(serial)) continue;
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
