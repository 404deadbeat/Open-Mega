namespace OpenMega.Core.Emulation;

/// <summary>
/// O-Mega's own player (no RetroArch): which systems it plays and with which core.
/// Its emulator entries point straight at the core DLL; the app runs them itself.
/// </summary>
public static class BuiltInPlayer
{
    /// <summary>Systems the player handles, and the core for each (the 3D ones draw with OpenGL).</summary>
    public static readonly (string Core, string Name, string[] Systems)[] Cores =
    [
        ("mesen", "Mesen", ["nes"]),
        ("snes9x", "Snes9x", ["snes"]),
        ("genesis_plus_gx", "Genesis Plus GX", ["genesis", "sms", "sg1000", "segacd"]),
        ("picodrive", "PicoDrive", ["sega32x"]),
        ("gambatte", "Gambatte", ["gb", "gbc"]),
        ("mgba", "mGBA", ["gba"]),
        ("mednafen_pce_fast", "Beetle PCE Fast", ["tg16", "tgcd"]),
        ("stella", "Stella", ["atari2600"]),
        ("mupen64plus_next", "Mupen64Plus-Next", ["n64"]),
        ("mednafen_psx_hw", "Beetle PSX HW", ["ps1"]),
        ("mednafen_saturn", "Beetle Saturn", ["saturn"]),
        ("flycast", "Flycast", ["dreamcast"]),
        ("dolphin", "Dolphin", ["gamecube"]),
        ("fbneo", "FinalBurn Neo", ["neogeo"]),
        ("pcsx2", "LRPS2 (PCSX2)", ["ps2"]),
        ("handy", "Handy", ["lynx"]),
        ("opera", "Opera", ["3do"]),
    ];

    public static bool IsOn(IEnumerable<EmulatorConfig> list) => list.Any(e => e.IsBuiltIn);

    /// <summary>Entries for the cores found in <paramref name="coresFolder"/>.</summary>
    public static List<EmulatorConfig> Entries(string coresFolder) =>
        Cores.Select(c => (c, dll: Path.Combine(coresFolder, c.Core + "_libretro.dll")))
            .Where(x => File.Exists(x.dll))
            .Select(x => new EmulatorConfig
            {
                Name = "O-Mega player · " + x.c.Name,
                Program = x.dll,
                Arguments = "",
                Systems = [.. x.c.Systems],
            })
            .ToList();

    /// <summary>
    /// Turns the player on (its entries go first, so they're used for their systems) or off (removed,
    /// so the next emulator for each system, usually RetroArch, is used again). Returns how many were added.
    /// </summary>
    public static int Set(List<EmulatorConfig> list, bool on, string? coresFolder)
    {
        list.RemoveAll(e => e.IsBuiltIn);
        if (!on || coresFolder is null) return 0;
        var entries = Entries(coresFolder);
        list.InsertRange(0, entries);
        return entries.Count;
    }

    /// <summary>The setting that lists the cores already offered (so one the player removed isn't added back).</summary>
    public const string KnownKey = "player.knownCores";

    /// <summary>The cores offered before this list was kept (beta78's 2D systems).</summary>
    public static readonly string[] FirstCores = ["mesen", "snes9x", "genesis_plus_gx", "picodrive", "gambatte", "mgba", "mednafen_pce_fast", "stella"];

    /// <summary>Systems the player learned for a core it already had (beta84); a known plain core name doesn't cover them.</summary>
    public static readonly string[] AddedLater = ["genesis_plus_gx:segacd", "mednafen_pce_fast:tgcd"];

    /// <summary>Every core:system pair the player offers now (what <see cref="KnownKey"/> is set to).</summary>
    public static IEnumerable<string> AllPairs() => Cores.SelectMany(c => c.Systems.Select(s => c.Core + ":" + s));

    /// <summary>
    /// With the player on: adds the systems that are new since the list was last set (<paramref name="known"/>: "core:system"
    /// pairs, or a plain core name for all its systems from before <see cref="AddedLater"/>). A new system of a core the
    /// player already runs joins that entry; a new core gets its own entry, after the player's other entries.
    /// Returns how many systems were added.
    /// </summary>
    public static int AddNew(List<EmulatorConfig> list, string? coresFolder, IReadOnlyCollection<string> known)
    {
        if (!IsOn(list) || coresFolder is null) return 0;
        var knownPairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in known)
            if (k.Contains(':')) knownPairs.Add(k);
            else if (Cores.FirstOrDefault(c => c.Core == k) is { Core: not null } core)
                foreach (var s in core.Systems)
                    if (!AddedLater.Contains(core.Core + ":" + s)) knownPairs.Add(core.Core + ":" + s);

        var added = 0;
        foreach (var entry in Entries(coresFolder))
        {
            var core = CoreOf(entry);
            var fresh = entry.Systems.Where(s => !knownPairs.Contains(core + ":" + s)).ToList();
            if (fresh.Count == 0) continue;
            if (list.FirstOrDefault(x => x.IsBuiltIn && CoreOf(x).Equals(core, StringComparison.OrdinalIgnoreCase)) is { } existing)
            {
                var more = fresh.Where(s => !existing.Systems.Contains(s)).ToList();
                existing.Systems = [.. existing.Systems, .. more];
                added += more.Count;
                continue;
            }
            entry.Systems = fresh;
            list.Insert(list.TakeWhile(e => e.IsBuiltIn).Count(), entry);
            added += fresh.Count;
        }
        return added;
    }

    /// <summary>"snes9x" from …\\snes9x_libretro.dll.</summary>
    public static string CoreOf(EmulatorConfig e) =>
        Path.GetFileNameWithoutExtension(e.Program).Replace("_libretro", "", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Where the player's cores are: O-Mega's own folder (<paramref name="own"/>) when it has any, otherwise the
    /// cores folder of the first RetroArch entry; null when neither. <paramref name="retroArchOnly"/>: RetroArch's only.
    /// </summary>
    public static string? CoresFolder(IEnumerable<EmulatorConfig> list, string? own = null, bool retroArchOnly = false) =>
        !retroArchOnly && own != null && Directory.Exists(own) && Directory.EnumerateFiles(own, "*_libretro.dll").Any()
            ? own
            : RetroArchCores(list);

    private static string? RetroArchCores(IEnumerable<EmulatorConfig> list) =>
        list.Where(e => e.IsRetroArch && File.Exists(e.Program))
            .Select(e => Path.Combine(Path.GetDirectoryName(e.Program)!, "cores"))
            .FirstOrDefault(Directory.Exists);
}
