using OpenMega.Core.Models;

namespace OpenMega.Core.Systems;

/// <summary>Platforms OpenMega supports. Accent colors are OpenMega's own palette.</summary>
public static class KnownSystems
{
    public static readonly IReadOnlyList<GameSystem> All =
    [
        new("nes",      "Nintendo Entertainment System", "NES",     "Nintendo", 1985, "#E5484D", [".nes", ".unf", ".fds"]),
        new("snes",     "Super Nintendo",                "SNES",    "Nintendo", 1991, "#8E6BFF", [".sfc", ".smc"]),
        new("n64",      "Nintendo 64",                   "N64",     "Nintendo", 1996, "#2FA84F", [".z64", ".n64", ".v64"]),
        new("gb",       "Game Boy",                      "GB",      "Nintendo", 1989, "#9BBC0F", [".gb"]),
        new("gbc",      "Game Boy Color",                "GBC",     "Nintendo", 1998, "#F5A524", [".gbc"]),
        new("gba",      "Game Boy Advance",              "GBA",     "Nintendo", 2001, "#5B5BD6", [".gba"]),
        new("gamecube", "Nintendo GameCube",             "GC",      "Nintendo", 2001, "#6A5ACD", [".iso", ".gcm", ".rvz", ".gcz", ".ciso"]),
        new("sg1000",   "SG-1000 / SC-3000 / Sega Card", "SG",      "Sega",     1983, "#9AA4B2", [".sg", ".sc"]),
        new("sms",      "Sega Master System",            "SMS",     "Sega",     1986, "#E03E3E", [".sms"]),
        new("genesis",  "Sega Genesis / Mega Drive",     "GEN",     "Sega",     1989, "#3E63DD", [".md", ".gen", ".smd"]),
        new("sega32x",  "Sega 32X",                      "32X",     "Sega",     1994, "#FFB224", [".32x"]),
        new("segacd",   "Sega CD / Mega-CD",             "SCD",     "Sega",     1992, "#0091FF", [".cue", ".chd"]),
        new("saturn",   "Sega Saturn",                   "SAT",     "Sega",     1995, "#6E56CF", [".cue", ".chd"]),
        new("dreamcast","Sega Dreamcast",                "DC",      "Sega",     1999, "#F76808", [".gdi", ".cdi", ".chd"]),
        new("tg16",     "TurboGrafx-16 / PC Engine",     "TG16",    "NEC",      1989, "#F76B15", [".pce"]),
        new("tgcd",     "TurboGrafx-CD / PC Engine CD",  "TGCD",    "NEC",      1990, "#E54D2E", [".cue", ".chd"]),
        new("ps1",      "PlayStation",                   "PS1",     "Sony",     1995, "#7D8597", [".cue", ".chd", ".pbp"]),
        new("ps2",      "PlayStation 2",                 "PS2",     "Sony",     2000, "#3B5BDB", [".iso", ".chd", ".cso"]),
        new("neogeo",   "Neo Geo",                       "NEO",     "SNK",      1990, "#D6A300", [".zip"]),
        new("atari2600","Atari 2600",                    "2600",    "Atari",    1977, "#C2410C", [".a26"]),
        new("lynx",     "Atari Lynx",                    "LYNX",    "Atari",    1989, "#B45309", [".lnx", ".lyx"]),
        new("3do",      "3DO Interactive Multiplayer",   "3DO",     "Panasonic",1993, "#4F6BED", [".iso", ".cue", ".chd"]),
        new("xbox",     "Xbox",                          "XBOX",    "Microsoft",2001, "#2E9E3E", [".iso", ".xiso"]),
    ];

    private static readonly Dictionary<string, GameSystem> ById =
        All.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);

    public static GameSystem? Find(string id) => ById.GetValueOrDefault(id);

    public static GameSystem Get(string id) =>
        Find(id) ?? new GameSystem(id, id, id.ToUpperInvariant(), "Unknown", 0, "#7D8597", []);
}
