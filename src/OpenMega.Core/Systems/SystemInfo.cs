namespace OpenMega.Core.Systems;

/// <summary>One BIOS file an emulator looks for, relative to RetroArch's system folder.</summary>
/// <param name="File">Where it goes, e.g. "scph5501.bin" or "dc/dc_boot.bin".</param>
/// <param name="Label">What it is, e.g. "USA BIOS".</param>
/// <param name="Sizes">Sizes a real one has, to catch a wrong file; empty = any size.</param>
public sealed record BiosFile(string File, string Label, long[] Sizes);

/// <param name="Required">True when games won't start without one of the files.</param>
/// <param name="Note">What the player should know, e.g. "One for your region is enough."</param>
public sealed record SystemBios(bool Required, string Note, IReadOnlyList<BiosFile> Files);

/// <summary>O-Mega's own short words about each system, and the BIOS files its emulator uses.</summary>
public static class SystemInfo
{
    private static readonly Dictionary<string, string> Descriptions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nes"] = "Nintendo's 8-bit console. It came out in Japan as the Famicom in 1983 and reached North America as the NES in 1985.",
        ["snes"] = "Nintendo's 16-bit console. It came out in Japan as the Super Famicom in 1990 and in North America in 1991.",
        ["n64"] = "Nintendo's 64-bit console, released in 1996 in Japan and North America. It kept cartridges and brought the analog stick to Nintendo's controller.",
        ["gb"] = "Nintendo's handheld from 1989, with a green-tinted screen and swappable cartridges.",
        ["gbc"] = "The Game Boy in color, from 1998. It also plays original Game Boy cartridges.",
        ["gba"] = "Nintendo's 32-bit handheld from 2001. It also plays Game Boy and Game Boy Color cartridges.",
        ["gamecube"] = "Nintendo's console from 2001, its first to use discs: small 8 cm optical discs.",
        ["sg1000"] = "Sega's first home console, released in Japan in 1983, the same day as Nintendo's Famicom.",
        ["sms"] = "Sega's 8-bit console. It came out in Japan as the Mark III in 1985 and in North America in 1986.",
        ["genesis"] = "Sega's 16-bit console. It came out in Japan as the Mega Drive in 1988 and in North America as the Genesis in 1989.",
        ["sega32x"] = "A 1994 add-on that sits on top of the Genesis and gives it 32-bit games on cartridges.",
        ["segacd"] = "A CD add-on for the Genesis. It came out in Japan as the Mega-CD in 1991 and in North America in 1992.",
        ["saturn"] = "Sega's 32-bit CD console with two processors. It came out in Japan in 1994 and in North America in 1995.",
        ["dreamcast"] = "Sega's last console, with a built-in modem. It came out in Japan in 1998 and in North America in 1999.",
        ["tg16"] = "NEC and Hudson Soft's console. It came out in Japan as the PC Engine in 1987 and in North America as the TurboGrafx-16 in 1989.",
        ["tgcd"] = "The CD add-on for the PC Engine and TurboGrafx-16. It came out in Japan in 1988 and in North America in 1990.",
        ["ps1"] = "Sony's first console, playing games on CD. It came out in Japan in 1994 and in North America in 1995.",
        ["ps2"] = "Sony's DVD-based console from 2000, which also plays most PlayStation games.",
        ["neogeo"] = "SNK's arcade system from 1990. The same games ran in arcades (MVS) and on the home console (AES).",
        ["atari2600"] = "Atari's cartridge console from 1977, first sold as the Video Computer System (VCS).",
        ["lynx"] = "Atari's colour handheld from 1989, designed by the makers of the Amiga.",
        ["3do"] = "A CD console standard from 1993, made by Panasonic, GoldStar and Sanyo to the 3DO Company's design.",
        ["xbox"] = "Microsoft's first console, released in 2001, with a built-in hard drive.",
    };

    private const long K = 1024;

    private static readonly Dictionary<string, SystemBios> Bios = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ps1"] = new(true, "One for your region is enough.",
        [
            new("scph5501.bin", "USA BIOS (SCPH-5501)", [512 * K]),
            new("scph5500.bin", "Japan BIOS (SCPH-5500)", [512 * K]),
            new("scph5502.bin", "Europe BIOS (SCPH-5502)", [512 * K]),
        ]),
        ["segacd"] = new(true, "Each region's games need that region's BIOS.",
        [
            new("bios_CD_U.bin", "USA BIOS", [128 * K]),
            new("bios_CD_E.bin", "Europe BIOS", [128 * K]),
            new("bios_CD_J.bin", "Japan BIOS", [128 * K]),
        ]),
        ["saturn"] = new(true, "Beetle Saturn needs one; normally each game uses its own region's BIOS.",
        [
            new("saturn_bios.bin", "Saturn BIOS (YabaSanshiro)", [512 * K]),
            new("mpr-17933.bin", "USA / Europe BIOS (Beetle Saturn)", [512 * K]),
            new("sega_101.bin", "Japan BIOS (Beetle Saturn)", [512 * K]),
        ]),
        ["tgcd"] = new(true, "CD games need the System Card 3.0.",
        [
            new("syscard3.pce", "System Card 3.0", [256 * K, 256 * K + 512]),
        ]),
        ["dreamcast"] = new(false, "Without them, the emulator uses its own built-in BIOS.",
        [
            new("dc/dc_boot.bin", "Dreamcast BIOS", [2048 * K]),
            new("dc/dc_flash.bin", "Dreamcast flash memory", [128 * K]),
        ]),
        ["gba"] = new(false, "Without it, the emulator uses its own built-in BIOS.",
        [
            new("gba_bios.bin", "Game Boy Advance BIOS", [16 * K]),
        ]),
        ["3do"] = new(true, "3DO games need one 3DO BIOS.",
        [
            new("panafz10.bin", "Panasonic FZ-10 BIOS", [1024 * K]),
            new("panafz1.bin", "Panasonic FZ-1 BIOS", [1024 * K]),
            new("goldstar.bin", "GoldStar GDO-101M BIOS", [1024 * K]),
        ]),
        ["lynx"] = new(false, "Handy has its own; the real boot ROM is optional.",
        [
            new("lynxboot.img", "Lynx boot ROM", [512]),
        ]),
        ["neogeo"] = new(true, "Neo Geo games need the Neo Geo BIOS set.",
        [
            new("neogeo.zip", "Neo Geo BIOS set (zip)", []),
        ]),
    };

    /// <summary>A sentence or two about the system, or null.</summary>
    public static string? Description(string systemId) => Descriptions.GetValueOrDefault(systemId);

    /// <summary>The BIOS files the system's emulator uses, or null when it needs none.</summary>
    public static SystemBios? BiosFor(string systemId) => Bios.GetValueOrDefault(systemId);

    /// <summary>Null if <paramref name="size"/> fits; otherwise why the file looks wrong.</summary>
    public static string? CheckSize(BiosFile bios, long size) =>
        bios.Sizes.Length == 0 || bios.Sizes.Contains(size) ? null
        : $"That file is {size / (double)K:0.#} KB, but a {bios.Label} is {string.Join(" or ", bios.Sizes.Select(s => $"{s / (double)K:0.#} KB"))}.";
}
