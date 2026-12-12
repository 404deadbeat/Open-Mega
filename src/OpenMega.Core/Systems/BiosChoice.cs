namespace OpenMega.Core.Systems;

/// <summary>
/// Choosing which BIOS a system uses. The emulators pick the BIOS from the console region they run as
/// (normally the game's own region), so making a BIOS "active" sets that region in the emulator's options.
/// No choice (null) means automatic: each game gets its own region's BIOS.
/// </summary>
public static class BiosChoice
{
    /// <summary>Global setting key + system id → the active BIOS file name; missing means automatic.</summary>
    public const string KeyPrefix = "bios.active.";

    private sealed record Region(string CoreDll, string OptionsName, string Key, string Auto, Dictionary<string, string> ByFile);

    // Values as the cores spell them (checked in the core files and their saved options).
    private static readonly Dictionary<string, Region> Regions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["saturn"] = new("mednafen_saturn", "Beetle Saturn", "beetle_saturn_region", "Auto Detect", new(StringComparer.OrdinalIgnoreCase)
        {
            ["mpr-17933.bin"] = "North America",
            ["sega_101.bin"] = "Japan",
        }),
        ["ps1"] = new("mednafen_psx_hw", "Beetle PSX HW", "beetle_psx_hw_region", "auto", new(StringComparer.OrdinalIgnoreCase)
        {
            ["scph5501.bin"] = "ntsc-u",
            ["scph5500.bin"] = "ntsc-j",
            ["scph5502.bin"] = "pal",
        }),
        ["segacd"] = new("genesis_plus_gx", "Genesis Plus GX", "genesis_plus_gx_region_detect", "auto", new(StringComparer.OrdinalIgnoreCase)
        {
            ["bios_CD_U.bin"] = "ntsc-u",
            ["bios_CD_J.bin"] = "ntsc-j",
            ["bios_CD_E.bin"] = "pal",
        }),
    };

    /// <summary>The system lets the player pick one of its BIOS files.</summary>
    public static bool CanChoose(string systemId) => Regions.ContainsKey(systemId);

    /// <summary>This file can be the active BIOS of the system.</summary>
    public static bool CanChoose(string systemId, string file) =>
        Regions.TryGetValue(systemId, out var r) && r.ByFile.ContainsKey(file);

    /// <summary>
    /// The emulator option that makes <paramref name="activeFile"/> the BIOS in use (automatic when null),
    /// or null when the system has no choice.
    /// </summary>
    public static (string CoreDll, string OptionsName, string Key, string Value)? OptionFor(string systemId, string? activeFile)
    {
        if (!Regions.TryGetValue(systemId, out var r)) return null;
        var value = activeFile != null && r.ByFile.TryGetValue(activeFile, out var v) ? v : r.Auto;
        return (r.CoreDll, r.OptionsName, r.Key, value);
    }
}
