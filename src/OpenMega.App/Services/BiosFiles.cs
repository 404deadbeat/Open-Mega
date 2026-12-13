using OpenMega.Core.Systems;

namespace OpenMega.App.Services;

/// <summary>
/// The BIOS folder in O-Mega's data folder: one folder per system that uses a BIOS, named after the system, each with
/// a note saying which files go there. Players drop their own BIOS files in; O-Mega copies them, under the names the
/// emulators expect, into Emulators\System (PS2's into its pcsx2\bios folder). BIOS files already in Emulators\System
/// are copied the other way, so the BIOS folder shows everything O-Mega has.
/// </summary>
public static class BiosFiles
{
    /// <summary>Each system's folder name inside BIOS (system names without characters Windows can't use).</summary>
    public static readonly IReadOnlyList<(string Id, string Folder)> Systems =
    [
        ("ps1", "PlayStation"),
        ("ps2", "PlayStation 2"),
        ("saturn", "Sega Saturn"),
        ("segacd", "Sega CD"),
        ("dreamcast", "Sega Dreamcast"),
        ("tgcd", "TurboGrafx-CD"),
        ("neogeo", "Neo Geo"),
        ("3do", "3DO"),
        ("gba", "Game Boy Advance"),
        ("lynx", "Atari Lynx"),
    ];

    private const string NoteName = "Put BIOS files here.txt";

    public static string Root(string dataRoot) => Path.Combine(dataRoot, "BIOS");

    /// <summary>The system's folder inside BIOS, or null when the system needs no BIOS.</summary>
    public static string? FolderFor(string dataRoot, string systemId) =>
        Systems.FirstOrDefault(s => s.Id.Equals(systemId, StringComparison.OrdinalIgnoreCase)) is { Folder: { } f } ? Path.Combine(Root(dataRoot), f) : null;

    /// <summary>
    /// Makes the folders and notes, then copies new BIOS files both ways. Returns what it did, for the log ("" when
    /// nothing changed). Never deletes anything; a different BIOS already in Emulators\System is kept as .before-omega.
    /// </summary>
    public static string Sync(string dataRoot)
    {
        var system = PlayerFiles.System(dataRoot);
        var root = Root(dataRoot);
        Directory.CreateDirectory(root);
        WriteIfChanged(Path.Combine(root, "README.txt"), RootNote());
        int toSystem = 0, toBios = 0;
        var unknown = new List<string>();
        foreach (var (id, name) in Systems)
        {
            var folder = Path.Combine(root, name);
            Directory.CreateDirectory(folder);
            WriteIfChanged(Path.Combine(folder, NoteName), SystemNote(id));
            var mine = Directory.EnumerateFiles(folder).Where(f => !IsNote(f)).ToList();

            if (id == "ps2")
            {
                var target = Path.Combine(system, "pcsx2", "bios");
                foreach (var f in mine) if (CopyIfNewer(f, Path.Combine(target, Path.GetFileName(f)))) toSystem++;
                if (Directory.Exists(target))
                    foreach (var f in Directory.EnumerateFiles(target))
                        if (CopyIfMissing(f, Path.Combine(folder, Path.GetFileName(f)))) toBios++;
                continue;
            }
            if (SystemInfo.BiosFor(id) is not { } bios) continue;

            var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in mine)
            {
                if (Match(bios, f) is not { } b) { unknown.Add($"{name}\\{Path.GetFileName(f)}"); continue; }
                placed.Add(b.File);
                if (CopyIfNewer(f, Path.Combine(system, b.File))) toSystem++;
            }
            foreach (var b in bios.Files)
            {
                var inSystem = Path.Combine(system, b.File);
                if (!placed.Contains(b.File) && File.Exists(inSystem) && CopyIfMissing(inSystem, Path.Combine(folder, Path.GetFileName(b.File))))
                    toBios++;
            }
        }
        var notes = new List<string>();
        if (toSystem > 0) notes.Add($"installed {toSystem} BIOS file(s) from the BIOS folder");
        if (toBios > 0) notes.Add($"copied {toBios} BIOS file(s) O-Mega already had into the BIOS folder");
        if (unknown.Count > 0) notes.Add("didn't recognise " + string.Join(", ", unknown));
        return string.Join("; ", notes);
    }

    /// <summary>How many of the systems that can't start without a BIOS have one.</summary>
    public static (int Ready, int Needed) Status(string dataRoot)
    {
        var system = PlayerFiles.System(dataRoot);
        var needed = Systems.Where(s => s.Id == "ps2" || SystemInfo.BiosFor(s.Id) is { Required: true }).ToList();
        return (needed.Count(s => GameLauncher.MissingBios(s.Id, system) is null), needed.Count);
    }

    /// <summary>
    /// Which of the system's BIOS files <paramref name="path"/> is: by its name first, otherwise by its size (and a
    /// region word in its name, when several BIOS files are the same size). Null when it can't tell.
    /// </summary>
    public static BiosFile? Match(SystemBios bios, string path)
    {
        var name = Path.GetFileName(path);
        if (bios.Files.FirstOrDefault(b => Path.GetFileName(b.File).Equals(name, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        long size;
        try { size = new FileInfo(path).Length; } catch (IOException) { return null; }
        var bySize = bios.Files.Where(b => b.Sizes.Length > 0 && SystemInfo.CheckSize(b, size) is null).ToList();
        if (bySize.Count == 1) return bySize[0];
        if (bySize.Count == 0) return null;
        var region = RegionOf(name);
        if (region is null) return null;
        var byRegion = bySize.Where(b => b.Label.Contains(region, StringComparison.OrdinalIgnoreCase)).ToList();
        return byRegion.Count == 1 ? byRegion[0] : null;
    }

    private static string? RegionOf(string fileName)
    {
        var n = " " + Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant().Replace('_', ' ').Replace('-', ' ') + " ";
        if (n.Contains("usa") || n.Contains("(u)") || n.Contains(" us ") || n.Contains(" u ") || n.Contains("america")) return "USA";
        if (n.Contains("jap") || n.Contains("(j)") || n.Contains(" jp ") || n.Contains(" j ")) return "Japan";
        if (n.Contains("eur") || n.Contains("(e)") || n.Contains(" eu ") || n.Contains(" e ") || n.Contains("pal")) return "Europe";
        return null;
    }

    private static bool IsNote(string path) =>
        Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path).StartsWith('.')
        || path.EndsWith(".before-omega", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Copies when the target is missing, or differs and the source arrived later (the old one kept as .before-omega).
    /// "Arrived" counts the creation time too: a BIOS dumped years ago but dropped in today is today's choice.
    /// </summary>
    private static bool CopyIfNewer(string source, string target)
    {
        var s = new FileInfo(source);
        var t = new FileInfo(target);
        if (t.Exists && (t.Length == s.Length && SameBytes(s, t) || Arrived(t) >= Arrived(s))) return false;
        Directory.CreateDirectory(t.DirectoryName!);
        if (t.Exists) File.Copy(target, target + ".before-omega", overwrite: true);
        File.Copy(source, target + ".partial", overwrite: true);
        File.Move(target + ".partial", target, overwrite: true);
        return true;
    }

    private static DateTime Arrived(FileInfo f) => f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc;

    private static bool CopyIfMissing(string source, string target)
    {
        if (File.Exists(target)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target);
        return true;
    }

    private static bool SameBytes(FileInfo a, FileInfo b)
    {
        if (a.Length > 64 * 1024 * 1024) return false;
        return File.ReadAllBytes(a.FullName).AsSpan().SequenceEqual(File.ReadAllBytes(b.FullName));
    }

    private static void WriteIfChanged(string path, string text)
    {
        if (File.Exists(path) && File.ReadAllText(path) == text) return;
        File.WriteAllText(path, text);
    }

    private static string RootNote() =>
        "O-Mega's BIOS folder\r\n" +
        "====================\r\n\r\n" +
        "Some consoles need a BIOS: a copy of the console's own start-up program. O-Mega can't include them, because\r\n" +
        "they belong to the console makers, so use the BIOS from your own console.\r\n\r\n" +
        "Open the folder for the system, read the note inside, and drop the file in. O-Mega picks it up the next time\r\n" +
        "it starts or a game starts; there's nothing else to do.\r\n\r\n" +
        "Systems not listed here don't need a BIOS.\r\n";

    private static string SystemNote(string id)
    {
        var name = KnownSystems.Get(id).Name;
        if (id == "ps2")
            return $"{name} BIOS\r\n\r\nNeeded: PS2 games won't start without it.\r\n\r\n" +
                   "Put your own PS2 BIOS file here (any name; one for your region is enough).\r\n";
        var bios = SystemInfo.BiosFor(id)!;
        var lines = string.Join("\r\n", bios.Files.Select(b => $"  {Path.GetFileName(b.File),-18} {b.Label}{SizeText(b)}"));
        return $"{name} BIOS\r\n\r\n" +
               (bios.Required ? $"Needed: {name} games won't start without one.\r\n" : "Optional: games run without it.\r\n") +
               bios.Note + "\r\n\r\n" +
               "Files O-Mega looks for:\r\n" + lines + "\r\n\r\n" +
               "Named like this, any file works. Named differently, O-Mega goes by its size (and a region word such as\r\n" +
               "USA, Japan or Europe in its name when several BIOS files are the same size).\r\n";
    }

    private static string SizeText(BiosFile b) => b.Sizes.Length == 0 ? "" : b.Sizes[0] >= 1024 ? $"  ({b.Sizes[0] / 1024} KB)" : $"  ({b.Sizes[0]} bytes)";
}
