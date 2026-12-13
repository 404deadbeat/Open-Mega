using OpenMega.Core.Emulation;

namespace OpenMega.App.Services;

/// <summary>
/// O-Mega's own emulator files, so its player doesn't depend on RetroArch's folder:
/// Data\Emulators\Cores (the emulator cores the player runs) and Data\Emulators\System (BIOS files, and the
/// memory cards and data some emulators keep there). RetroArch, when O-Mega starts it, is pointed at the same
/// System folder, so both use one set of BIOS files and memory cards.
/// </summary>
public static class PlayerFiles
{
    public static string Cores(string dataRoot) => Path.Combine(dataRoot, "Emulators", "Cores");
    public static string System(string dataRoot) => Path.Combine(dataRoot, "Emulators", "System");

    /// <summary>
    /// The emulator cores and their data that come with O-Mega (Bundled\ beside the program), so nothing has to be
    /// downloaded or installed: copied into Data once, never over a file already there. A core installed this way
    /// gets its player entries (all of them on a fresh install). Returns what it did, for the log.
    /// </summary>
    public static string FromBundle(string dataRoot, EmulatorRegistry registry, string? appDir = null)
    {
        var bundle = Path.Combine(appDir ?? AppContext.BaseDirectory, "Bundled");
        if (!Directory.Exists(bundle)) return "";
        var notes = new List<string>();
        var cores = Cores(dataRoot);
        Directory.CreateDirectory(cores);

        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(Path.Combine(bundle, "Cores")))
            foreach (var dll in Directory.EnumerateFiles(Path.Combine(bundle, "Cores"), "*_libretro.dll"))
            {
                var target = Path.Combine(cores, Path.GetFileName(dll));
                if (File.Exists(target)) continue;
                File.Copy(dll, target + ".partial", overwrite: true);
                File.Move(target + ".partial", target);
                installed.Add(Path.GetFileName(dll));
            }
        if (installed.Count > 0) notes.Add($"installed {installed.Count} emulator core(s) that come with O-Mega");
        if (Directory.Exists(Path.Combine(bundle, "System")))
        {
            Directory.CreateDirectory(System(dataRoot));
            if (CopyMissing(Path.Combine(bundle, "System"), System(dataRoot)) is var files and > 0) notes.Add($"added {files} emulator data file(s)");
        }

        // Player entries for the cores just installed (a removed entry of a core that was already here stays removed).
        var list = registry.Load();
        var fresh = BuiltInPlayer.Entries(cores)
            .Where(e => installed.Contains(Path.GetFileName(e.Program)) || !list.Any(x => x.IsBuiltIn))
            .Where(e => !list.Any(x => x.Program.Equals(e.Program, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (fresh.Count > 0)
        {
            list.InsertRange(0, fresh);
            registry.Save(list);
            notes.Add($"{fresh.Count} player entr{(fresh.Count == 1 ? "y" : "ies")} added");
        }
        return string.Join("; ", notes);
    }

    /// <summary>
    /// Once, and again for anything new: copies the player's cores and RetroArch's system folder into O-Mega's
    /// own folders (RetroArch's stay as they are), then points the player's entries at O-Mega's cores.
    /// Returns what it did, for the log (empty when there was nothing to do).
    /// </summary>
    public static string Adopt(string dataRoot, EmulatorRegistry registry)
    {
        var notes = new List<string>();
        var list = registry.Load();
        var retroArchSystem = RetroArchSystem(list);
        var cores = Cores(dataRoot);
        Directory.CreateDirectory(cores);

        // Cores: any the player knows that RetroArch has and O-Mega doesn't yet.
        var copied = 0;
        foreach (var from in BuiltInPlayer.CoresFolder(list, retroArchOnly: true) is { } raCores
                     ? BuiltInPlayer.Cores.Select(c => Path.Combine(raCores, c.Core + "_libretro.dll")).Where(File.Exists)
                     : [])
        {
            var to = Path.Combine(cores, Path.GetFileName(from));
            if (File.Exists(to)) continue;
            File.Copy(from, to);
            copied++;
        }
        if (copied > 0) notes.Add($"copied {copied} emulator core(s) to {cores}");

        // System folder: copied whole the first time (BIOS files, Dreamcast memory cards, Dolphin's data).
        var system = System(dataRoot);
        if (!Directory.Exists(system) && retroArchSystem is { } ras && Directory.Exists(ras))
        {
            var partial = system + ".partial";
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
            CopyFolder(ras, partial);
            Directory.Move(partial, system);
            notes.Add($"copied the BIOS folder {ras} to {system}");
        }
        else if (Directory.Exists(system) && retroArchSystem is { } later && Directory.Exists(later)
                 && !Path.GetFullPath(later).TrimEnd('\\').Equals(Path.GetFullPath(system).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            // Later starts: files put in RetroArch's folder since (a new BIOS) come across too. Files O-Mega
            // already has are never replaced, so its memory cards stay its own.
            var added = CopyMissing(later, system);
            if (added > 0) notes.Add($"copied {added} new file(s) from {later}");
        }
        Directory.CreateDirectory(system);

        // The player's entries run O-Mega's copy of each core.
        var moved = 0;
        foreach (var e in list.Where(e => e.IsBuiltIn))
        {
            var own = Path.Combine(cores, Path.GetFileName(e.Program));
            if (!e.Program.Equals(own, StringComparison.OrdinalIgnoreCase) && File.Exists(own)) { e.Program = own; moved++; }
        }
        if (moved > 0)
        {
            registry.Save(list);
            notes.Add($"{moved} player entr{(moved == 1 ? "y" : "ies")} now use O-Mega's cores");
        }
        return string.Join("; ", notes);
    }

    /// <summary>RetroArch's system folder (from its own settings), or null without RetroArch.</summary>
    public static string? RetroArchSystem(IEnumerable<EmulatorConfig> list)
    {
        if (list.FirstOrDefault(e => e.IsRetroArch && File.Exists(e.Program)) is not { } ra) return null;
        var raDir = Path.GetDirectoryName(ra.Program)!;
        var cfg = Path.Combine(raDir, "retroarch.cfg");
        var dir = (File.Exists(cfg) ? File.ReadLines(cfg) : [])
            .Select(l => l.Split('=', 2)).Where(p => p.Length == 2 && p[0].Trim() == "system_directory")
            .Select(p => p[1].Trim().Trim('"')).FirstOrDefault() ?? ":\\system";
        return dir.StartsWith(':') ? Path.Combine(raDir, dir.TrimStart(':', '\\', '/')) : dir;
    }

    private static int CopyMissing(string from, string to)
    {
        var added = 0;
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            if (File.Exists(target)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
            added++;
        }
        return added;
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
    }
}
