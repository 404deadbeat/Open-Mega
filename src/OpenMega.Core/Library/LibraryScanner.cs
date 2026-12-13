using System.IO.Compression;
using System.Text.RegularExpressions;
using OpenMega.Core.Models;
using OpenMega.Core.Systems;

namespace OpenMega.Core.Library;

public sealed record ScanProgress(int FilesSeen, int GamesFound, string CurrentFolder);

public sealed record ScanResult(
    IReadOnlyList<Game> Games,
    int FilesSeen,
    int Recognised,
    int DuplicatesSkipped,
    int BadDumpsSkipped,
    int UnreadableArchives);

/// <summary>
/// Finds games in a folder tree. Systems are detected from the file extension, or for .zip
/// from the extension of the file inside. Multiple versions of the same game are reduced to
/// the best one (verified dump, USA/World first); bad dumps, hacks, trainers and overdumps are skipped.
/// </summary>
public static partial class LibraryScanner
{
    private static readonly Dictionary<string, string> SystemByExtension = BuildExtensionMap();

    private static Dictionary<string, string> BuildExtensionMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Disc formats are shared by several systems, so they aren't mapped by extension alone.
        var ambiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".cue", ".chd", ".zip", ".pbp", ".iso", ".bin" };
        foreach (var s in KnownSystems.All)
            foreach (var e in s.Extensions)
                if (!ambiguous.Contains(e)) map.TryAdd(e, s.Id);
        return map;
    }

    public static ScanResult Scan(string root, IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        var candidates = new List<(Game Game, int Score)>();
        int seen = 0, bad = 0, unreadable = 0;
        var lastReport = DateTime.MinValue;

        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
        foreach (var path in Directory.EnumerateFiles(root, "*", options))
        {
            ct.ThrowIfCancellationRequested();
            seen++;
            if (progress != null && (DateTime.UtcNow - lastReport).TotalMilliseconds > 120)
            {
                lastReport = DateTime.UtcNow;
                progress.Report(new ScanProgress(seen, candidates.Count, Path.GetDirectoryName(path) ?? root));
            }

            var ext = Path.GetExtension(path);
            string? system;
            if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                system = SystemInsideZip(path, out var ok);
                if (!ok) unreadable++;
            }
            else if (ext.Equals(".7z", StringComparison.OrdinalIgnoreCase))
            {
                system = SystemInside7z(path, root, out var ok);
                if (!ok) unreadable++;
            }
            else system = NeedsContentCheck(ext) ? SystemFromContent(path, ext) : SystemByExtension.GetValueOrDefault(ext);
            // Disc images several systems share: the folder they're in says which (".\\PS2\\game.iso").
            if (system is null && DiscImages.Contains(ext)) system = SystemFromFolders(path, root);
            if (system is null) continue;

            var name = Path.GetFileNameWithoutExtension(path);
            if (IsBadDump(name)) { bad++; continue; }

            candidates.Add((new Game
            {
                Title = CleanTitle(name),
                SystemId = system,
                FilePath = path,
                AddedAt = DateTime.UtcNow,
            }, Score(name)));
        }

        var best = candidates
            .GroupBy(c => (c.Game.SystemId, Key: c.Game.Title.ToLowerInvariant()))
            .Select(g => g.OrderByDescending(c => c.Score).ThenBy(c => c.Game.FilePath!.Length).First().Game)
            .ToList();

        progress?.Report(new ScanProgress(seen, best.Count, root));
        return new ScanResult(best, seen, candidates.Count, candidates.Count - best.Count, bad, unreadable);
    }

    /// <summary>File types several systems (or other programs) use: the file itself says what it is.</summary>
    private static bool NeedsContentCheck(string ext) =>
        ext.Equals(".bin", StringComparison.OrdinalIgnoreCase) || ext.Equals(".iso", StringComparison.OrdinalIgnoreCase) || ext.Equals(".md", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Genesis / 32X cartridges say "SEGA" at 0x100 (so a README.md isn't a game); GameCube discs have
    /// C2 33 9F 3D at 0x1C. Null when the file doesn't say (a CD track .bin, a PC .iso, a text file).
    /// </summary>
    public static string? SystemFromContent(string path, string ext)
    {
        if (!NeedsContentCheck(ext)) return null;
        try
        {
            using var f = File.OpenRead(path);
            var head = new byte[0x110];
            var n = f.Read(head, 0, head.Length);
            if (ext.Equals(".iso", StringComparison.OrdinalIgnoreCase))
                return n >= 0x20 && head[0x1C] == 0xC2 && head[0x1D] == 0x33 && head[0x1E] == 0x9F && head[0x1F] == 0x3D ? "gamecube" : null;
            // Cartridges are small; a CD track .bin is hundreds of MB.
            if (f.Length > 16 * 1024 * 1024 || n < 0x110) return null;
            var sega = System.Text.Encoding.ASCII.GetString(head, 0x100, 16);
            if (!sega.StartsWith("SEGA", StringComparison.Ordinal) && !sega.StartsWith(" SEGA", StringComparison.Ordinal)) return null;
            return sega.Contains("32X", StringComparison.Ordinal) ? "sega32x" : "genesis";
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>Disc images found loose; their system comes from the folder (a .bin is a track of a .cue).</summary>
    private static readonly HashSet<string> DiscImages = new(StringComparer.OrdinalIgnoreCase) { ".cue", ".chd", ".iso", ".pbp", ".cdi" };

    /// <summary>Folder names that say which system the disc games in them are for (longer names first).</summary>
    private static readonly (string System, string[] Names)[] FolderNames =
    [
        ("ps2", ["playstation 2", "playstation2", "ps2"]),
        ("ps1", ["playstation 1", "playstation", "psx", "ps1"]),
        ("segacd", ["sega cd", "segacd", "mega cd", "mega-cd", "megacd"]),
        ("saturn", ["saturn"]),
        ("dreamcast", ["dreamcast"]),
        ("tgcd", ["turbografx-cd", "turbografx cd", "pc engine cd", "pc-engine cd", "pcecd", "tgcd"]),
        ("3do", ["3do"]),
        ("gamecube", ["gamecube", "gcube", "ngc"]),
        ("xbox", ["original xbox", "xbox og", "xbox"]),
    ];

    /// <summary>The system a folder on the way to <paramref name="path"/> is named after (nearest first), or null.</summary>
    public static string? SystemFromFolders(string path, string root)
    {
        var stop = Path.GetDirectoryName(Path.GetFullPath(root).TrimEnd('\\', '/'));
        for (var dir = Path.GetDirectoryName(path); dir != null && dir != stop; dir = Path.GetDirectoryName(dir))
        {
            var name = Path.GetFileName(dir).ToLowerInvariant();
            // "Xbox 360" isn't the Xbox.
            if (name.Contains("360")) continue;
            foreach (var (system, names) in FolderNames)
                if (names.Any(n => Regex.IsMatch(name, $@"(^|[^a-z0-9]){Regex.Escape(n)}($|[^a-z0-9])")))
                    return system;
        }
        return null;
    }

    /// <summary>A .7z's system: from the files inside, or for a disc image inside, from the folder.</summary>
    private static string? SystemInside7z(string path, string root, out bool readable)
    {
        readable = true;
        try
        {
            using var archive = SharpCompress.Archives.SevenZip.SevenZipArchive.OpenArchive(path);
            var names = archive.Entries.Where(e => !e.IsDirectory).Select(e => e.Key ?? "").ToList();
            foreach (var name in names)
                if (SystemByExtension.TryGetValue(Path.GetExtension(name), out var s)) return s;
            return names.Any(n => DiscImages.Contains(Path.GetExtension(n)) || n.EndsWith(".gdi", StringComparison.OrdinalIgnoreCase))
                ? SystemFromFolders(path, root) : null;
        }
        catch { readable = false; return null; }
    }

    private static string? SystemInsideZip(string path, out bool readable)
    {
        readable = true;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            foreach (var entry in zip.Entries)
                if (SystemByExtension.TryGetValue(Path.GetExtension(entry.Name), out var s))
                    return s;
            return null;
        }
        catch { readable = false; return null; }
    }

    /// <summary>"Legend of Zelda, The (U) (PRG1) [!]" → "The Legend of Zelda"</summary>
    public static string CleanTitle(string fileName)
    {
        var t = Tags().Replace(fileName, "");
        t = Regex.Replace(t, @"[_]+", " ");
        t = Regex.Replace(t, @"\s{2,}", " ").Trim(' ', '-', '.');
        var m = TrailingArticle().Match(t);
        if (m.Success) t = $"{m.Groups[2].Value} {m.Groups[1].Value}{m.Groups[3].Value}";
        return t.Length == 0 ? fileName : t;
    }

    /// <summary>GoodTools / No-Intro flags for bad dumps, hacks, trainers, overdumps, fixes, pirates.</summary>
    public static bool IsBadDump(string fileName) => BadFlags().IsMatch(fileName);

    private static int Score(string name)
    {
        var s = 0;
        if (name.Contains("[!]")) s += 10;
        if (Regex.IsMatch(name, @"\((U|USA|W|World|JU|UE)\b", RegexOptions.IgnoreCase)) s += 5;
        else if (Regex.IsMatch(name, @"\((E|Europe)\b", RegexOptions.IgnoreCase)) s += 2;
        if (Regex.IsMatch(name, @"\((Beta|Proto|Sample|Demo)", RegexOptions.IgnoreCase)) s -= 6;
        if (Regex.IsMatch(name, @"\[a\d*\]")) s -= 1;
        return s;
    }

    [GeneratedRegex(@"\s*(\([^)]*\)|\[[^\]]*\])")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\[(b|h|o|t|f|T[+-]|p)\d*[^\]]*\]")]
    private static partial Regex BadFlags();

    [GeneratedRegex(@"^(.*), (The|A|An)( - .*)?$")]
    private static partial Regex TrailingArticle();
}
