namespace OpenMega.Core.Emulation;

/// <summary>Finds RetroArch and turns its installed cores into emulator entries.</summary>
public static class RetroArch
{
    /// <summary>Libretro core file name (without _libretro.dll) → OpenMega systems, best cores first.</summary>
    private static readonly (string Core, string Name, string[] Systems)[] Cores =
    [
        ("mupen64plus_next", "Mupen64Plus-Next", ["n64"]),
        ("parallel_n64", "ParaLLEl N64", ["n64"]),
        ("mesen", "Mesen", ["nes"]),
        ("nestopia", "Nestopia", ["nes"]),
        ("fceumm", "FCEUmm", ["nes"]),
        ("snes9x", "Snes9x", ["snes"]),
        ("bsnes", "bsnes", ["snes"]),
        ("genesis_plus_gx", "Genesis Plus GX", ["genesis", "segacd", "sms", "sg1000"]),
        ("picodrive", "PicoDrive", ["genesis", "segacd", "sega32x", "sms"]),
        ("mgba", "mGBA", ["gba", "gb", "gbc"]),
        ("gambatte", "Gambatte", ["gb", "gbc"]),
        ("sameboy", "SameBoy", ["gb", "gbc"]),
        ("mednafen_pce_fast", "Beetle PCE Fast", ["tg16", "tgcd"]),
        ("mednafen_pce", "Beetle PCE", ["tg16", "tgcd"]),
        ("mednafen_saturn", "Beetle Saturn", ["saturn"]), // YabaSanshiro shows only black with RetroArch 1.22.2
        ("yabasanshiro", "YabaSanshiro", ["saturn"]),
        ("swanstation", "SwanStation", ["ps1"]),
        ("mednafen_psx_hw", "Beetle PSX HW", ["ps1"]),
        ("mednafen_psx", "Beetle PSX", ["ps1"]),
        ("pcsx_rearmed", "PCSX ReARMed", ["ps1"]),
        ("fbneo", "FinalBurn Neo", ["neogeo"]),
        ("stella", "Stella", ["atari2600"]),
        ("gearsystem", "Gearsystem", ["sms", "sg1000"]),
        ("smsplus", "SMS Plus GX", ["sms"]),
        ("dolphin", "Dolphin", ["gamecube"]),
        ("flycast", "Flycast", ["dreamcast"]),
        ("pcsx2", "LRPS2 (PCSX2)", ["ps2"]),
    ];

    public static IEnumerable<string> LikelyFolders()
    {
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            var root = drive.RootDirectory.FullName;
            yield return Path.Combine(root, "RetroArch-Win64");
            yield return Path.Combine(root, "RetroArch");
            yield return Path.Combine(root, "Program Files", "RetroArch");
            yield return Path.Combine(root, "All Retro Games", "RetroArchPC", "Retroarch");
        }
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RetroArch");
    }

    public static string? Find() =>
        LikelyFolders().Select(f => Path.Combine(f, "retroarch.exe")).FirstOrDefault(File.Exists);

    /// <summary>One entry per installed core OpenMega knows, each for the systems that core plays.</summary>
    public static List<EmulatorConfig> EntriesFor(string retroarchExe)
    {
        var cores = Path.Combine(Path.GetDirectoryName(retroarchExe)!, "cores");
        var list = new List<EmulatorConfig>();
        foreach (var (core, name, systems) in Cores)
        {
            var dll = Path.Combine(cores, core + "_libretro.dll");
            if (!File.Exists(dll)) continue;
            list.Add(new EmulatorConfig
            {
                Name = $"RetroArch · {name}",
                Program = retroarchExe,
                Arguments = $"-L \"cores\\{core}_libretro.dll\" \"{{rom}}\"",
                Systems = [.. systems],
            });
        }
        return list;
    }
}
