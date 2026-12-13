using SharpCompress.Archives.SevenZip;
using SharpCompress.Readers;

namespace OpenMega.App.Services;

/// <summary>
/// Games kept as .7z: unpacked once into Data\Unpacked\&lt;name&gt; the first time they're played, and reused after
/// (disc games are too big to unpack at every start). The .7z itself is never changed.
/// </summary>
public static class Unpacked
{
    public static string Folder(string dataRoot) => Path.Combine(dataRoot, "Unpacked");

    /// <summary>Disc image types to start from, in order (a .cue before the .bin tracks it lists).</summary>
    private static readonly string[] Starts = ["cue", "gdi", "m3u", "chd", "iso", "cdi", "pbp", "ccd"];

    /// <summary>
    /// The game file inside <paramref name="archive"/>, unpacked (once). <paramref name="extensions"/>: the files the
    /// emulator takes, without dots. Throws IOException when there's no room or the archive is damaged.
    /// </summary>
    public static string Get(string archive, IReadOnlyCollection<string> extensions, string dataRoot)
    {
        var info = new FileInfo(archive);
        var dir = Path.Combine(Folder(dataRoot), Path.GetFileNameWithoutExtension(archive));
        var marker = Path.Combine(dir, ".omega-unpacked");
        // The marker says which archive (size and date) this copy came from, so a replaced .7z is unpacked again.
        var stamp = $"{info.Length}|{info.LastWriteTimeUtc:O}";
        if (!File.Exists(marker) || File.ReadAllText(marker) != stamp)
        {
            var partial = dir + ".partial";
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
            Unpack(archive, partial);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            Directory.Move(partial, dir);
            File.WriteAllText(marker, stamp);
        }

        var files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".omega-unpacked", StringComparison.Ordinal)).ToList();
        string Ext(string f) => Path.GetExtension(f).TrimStart('.').ToLowerInvariant();
        var takes = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
        foreach (var start in Starts)
            if (takes.Contains(start) && files.FirstOrDefault(f => Ext(f) == start) is { } disc) return disc;
        return files.Where(f => takes.Contains(Ext(f))).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault()
               ?? files.OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault()
               ?? throw new IOException("The .7z has no files in it.");
    }

    private static void Unpack(string archive, string folder)
    {
        Directory.CreateDirectory(folder);
        using var sevenZip = SevenZipArchive.OpenArchive(archive, new ReaderOptions());
        using var reader = sevenZip.ExtractAllEntries();
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        while (reader.MoveToNextEntry())
        {
            if (reader.Entry.IsDirectory || reader.Entry.Key is not { } key) continue;
            var target = Path.GetFullPath(Path.Combine(folder, key));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // never outside the folder
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var output = File.Create(target);
            reader.WriteEntryTo(output);
        }
    }
}
