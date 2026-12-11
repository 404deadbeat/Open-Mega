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
        new("genesis",  "Sega Genesis / Mega Drive",     "GEN",     "Sega",     1989, "#3E63DD", [".md", ".gen", ".smd"]),
        new("segacd",   "Sega CD / Mega-CD",             "SCD",     "Sega",     1992, "#0091FF", [".cue", ".chd"]),
        new("saturn",   "Sega Saturn",                   "SAT",     "Sega",     1995, "#6E56CF", [".cue", ".chd"]),
        new("tg16",     "TurboGrafx-16 / PC Engine",     "TG16",    "NEC",      1989, "#F76B15", [".pce"]),
        new("tgcd",     "TurboGrafx-CD / PC Engine CD",  "TGCD",    "NEC",      1990, "#E54D2E", [".cue", ".chd"]),
        new("ps1",      "PlayStation",                   "PS1",     "Sony",     1995, "#7D8597", [".cue", ".chd", ".pbp"]),
        new("neogeo",   "Neo Geo",                       "NEO",     "SNK",      1990, "#D6A300", [".zip"]),
        new("atari2600","Atari 2600",                    "2600",    "Atari",    1977, "#C2410C", [".a26"]),
    ];

    private static readonly Dictionary<string, GameSystem> ById =
        All.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);

    public static GameSystem? Find(string id) => ById.GetValueOrDefault(id);

    public static GameSystem Get(string id) =>
        Find(id) ?? new GameSystem(id, id, id.ToUpperInvariant(), "Unknown", 0, "#7D8597", []);
}
