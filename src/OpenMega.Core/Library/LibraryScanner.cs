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
            else system = SystemByExtension.GetValueOrDefault(ext);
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
