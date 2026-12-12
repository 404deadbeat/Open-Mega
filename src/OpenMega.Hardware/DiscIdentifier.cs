using System.Text;
using System.Text.RegularExpressions;
using OpenMega.Core.Hardware;
using OpenMega.Core.Systems;

namespace OpenMega.Hardware;

/// <summary>
/// Identifies a game disc from the data the disc itself carries, using only what Windows
/// already exposes for an inserted disc (its files and its first data sector). Read-only.
/// </summary>
public static partial class DiscIdentifier
{
    public static DiscInfo Identify(string driveRoot)
    {
        string? label = null;
        try { label = new DriveInfo(driveRoot).VolumeLabel; } catch { /* unreadable label */ }
        var drive = driveRoot.TrimEnd('\\');

        // PlayStation: SYSTEM.CNF names the boot executable, which is the product code.
        var cnf = Path.Combine(driveRoot, "SYSTEM.CNF");
        if (TryReadText(cnf) is { } cnfText)
        {
            var m = BootLine().Match(cnfText);
            if (m.Success)
            {
                var isPs2 = m.Groups["key"].Value.Equals("BOOT2", StringComparison.OrdinalIgnoreCase);
                var code = m.Groups["code"].Value.Replace('_', '-').Replace(".", "");
                return isPs2
                    ? new DiscInfo(drive, label, null, "PlayStation 2 (not supported)", code, label)
                    : new DiscInfo(drive, label, "ps1", KnownSystems.Get("ps1").Name, code, label);
            }
        }

        // Neo Geo CD discs carry an IPL.TXT load list in the root.
        if (File.Exists(Path.Combine(driveRoot, "IPL.TXT")))
            return new DiscInfo(drive, label, null, "Neo Geo CD", null, label);

        // Sega discs: system header in the first data sector.
        if (ReadFirstSector(drive) is { } s)
        {
            if (Ascii(s, 0x00, 16).StartsWith("SEGA SEGASATURN"))
                return new DiscInfo(drive, label, "saturn", KnownSystems.Get("saturn").Name,
                    Ascii(s, 0x20, 10), NullIfEmpty(Ascii(s, 0x60, 112)) ?? label);
            // Dreamcast: only burned discs (CD-R) show their header to a normal drive; a pressed
            // GD-ROM keeps the game in an area a PC drive can't read. Recognised, not played from here.
            if (Ascii(s, 0x00, 16).StartsWith("SEGA SEGAKATANA"))
                return new DiscInfo(drive, label, null, "Dreamcast (play it from a copy in your games folder)",
                    NullIfEmpty(Ascii(s, 0x40, 10)), NullIfEmpty(Ascii(s, 0x80, 128)) ?? label);
            if (Ascii(s, 0x00, 16).StartsWith("SEGADISCSYSTEM"))
                return new DiscInfo(drive, label, "segacd", KnownSystems.Get("segacd").Name,
                    NullIfEmpty(Ascii(s, 0x180, 14)),
                    NullIfEmpty(Ascii(s, 0x150, 48)) ?? NullIfEmpty(Ascii(s, 0x120, 48)) ?? label);
        }

        return new DiscInfo(drive, label, null, "Unknown disc", null, label);
    }

    private static byte[]? ReadFirstSector(string drive)
    {
        try
        {
            using var h = File.OpenHandle($@"\\.\{drive}", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buf = new byte[2048];
            return RandomAccess.Read(h, buf, 0) == buf.Length ? buf : null;
        }
        catch { return null; }
    }

    private static string? TryReadText(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch { return null; }
    }

    private static string Ascii(byte[] b, int offset, int len) =>
        Regex.Replace(Encoding.ASCII.GetString(b, offset, Math.Min(len, b.Length - offset)), @"[^\x20-\x7E]", " ").Trim();

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : Regex.Replace(s, @"\s{2,}", " ");

    [GeneratedRegex(@"(?<key>BOOT2?)\s*=\s*cdrom0?:\\?(?<code>[A-Z]{4}[_-]\d{3}\.\d{2})", RegexOptions.IgnoreCase)]
    private static partial Regex BootLine();
}
