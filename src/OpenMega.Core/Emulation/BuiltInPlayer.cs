namespace OpenMega.Core.Emulation;

/// <summary>
/// O-Mega's own player (no RetroArch): which systems it plays and with which core.
/// Its emulator entries point straight at the core DLL; the app runs them itself.
/// </summary>
public static class BuiltInPlayer
{
    /// <summary>Systems the player handles so far (drawn without the graphics card), and the core for each.</summary>
    public static readonly (string Core, string Name, string[] Systems)[] Cores =
    [
        ("mesen", "Mesen", ["nes"]),
        ("snes9x", "Snes9x", ["snes"]),
        ("genesis_plus_gx", "Genesis Plus GX", ["genesis", "sms", "sg1000"]),
        ("picodrive", "PicoDrive", ["sega32x"]),
        ("gambatte", "Gambatte", ["gb", "gbc"]),
        ("mgba", "mGBA", ["gba"]),
        ("mednafen_pce_fast", "Beetle PCE Fast", ["tg16"]),
        ("stella", "Stella", ["atari2600"]),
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

    /// <summary>The cores folder of the first RetroArch entry, or null.</summary>
    public static string? CoresFolder(IEnumerable<EmulatorConfig> list) =>
        list.Where(e => e.IsRetroArch && File.Exists(e.Program))
            .Select(e => Path.Combine(Path.GetDirectoryName(e.Program)!, "cores"))
            .FirstOrDefault(Directory.Exists);
}
