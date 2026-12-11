using OpenMega.Core.Models;
using OpenMega.Core.Services;

namespace OpenMega.Data;

/// <summary>
/// Fills an empty library with clearly-marked placeholder entries (invented titles,
/// no files) so the dashboard can be tested before library scanning exists (Phase 3).
/// Demo rows have is_demo = 1 and are removed once real games are added.
/// </summary>
public static class DemoLibrarySeeder
{
    private static readonly (string Title, string System, int Year, string Publisher, string Genre, string Desc)[] Demo =
    [
        ("Star Courier",        "snes",    1993, "Demo Studio", "Shooter",   "Deliver parcels across a collapsing galaxy at light speed."),
        ("Neon Drift",          "genesis", 1992, "Demo Studio", "Racing",    "Night-time street racing through a synthwave city."),
        ("Kingdom of Ashes",    "ps1",     1998, "Demo Studio", "RPG",       "A sprawling role-playing epic about rebuilding a burned realm."),
        ("Pocket Rangers",      "gb",      1990, "Demo Studio", "Action",    "Tiny heroes, big adventure, four shades of green."),
        ("Skyline Strikers",    "n64",     1998, "Demo Studio", "Sports",    "Rooftop soccer with jetpacks. Four players, zero rules."),
        ("Moonlit Manor",       "saturn",  1996, "Demo Studio", "Adventure", "Explore a haunted estate where every room hides a puzzle."),
        ("Turbo Tanuki",        "tg16",    1991, "Demo Studio", "Platformer","A speedy raccoon dog races to save the forest festival."),
        ("Castle Crumble",      "nes",     1988, "Demo Studio", "Puzzle",    "Topple towers block by block before the king notices."),
        ("Abyss Diver",         "segacd",  1993, "Demo Studio", "Action",    "Descend into the ocean trench with full-motion cutscenes."),
        ("Fist of the Arena",   "neogeo",  1994, "Demo Studio", "Fighting",  "Twelve fighters, one ring, endless rematches."),
        ("Garden Gnome Golf",   "gba",     2002, "Demo Studio", "Sports",    "Mini golf across absurdly overgrown back yards."),
        ("Comet Quest",         "snes",    1995, "Demo Studio", "RPG",       "Chase a falling comet across a world on the brink."),
        ("Pixel Pilots",        "atari2600",1982,"Demo Studio", "Shooter",   "Dogfights drawn in glorious blocky chunks."),
        ("Crystal Caverns",     "gbc",     1999, "Demo Studio", "Adventure", "Mine colorful crystals and dodge cave critters."),
    ];

    public static bool SeedIfEmpty(ILibraryRepository library, long profileId)
    {
        if (library.CountGames() > 0) return false;
        var now = DateTime.UtcNow;
        var i = 0;
        foreach (var d in Demo)
        {
            var id = library.AddGame(new Game
            {
                Title = d.Title, SystemId = d.System, Year = d.Year, Publisher = d.Publisher,
                Genre = d.Genre, Description = d.Desc, IsDemo = true,
                AddedAt = now.AddHours(-i * 7),
            });
            if (i % 3 == 0) library.RecordPlay(profileId, id, TimeSpan.FromMinutes(20 + i * 5));
            if (i % 4 == 1) library.SetFavorite(profileId, id, true);
            i++;
        }
        return true;
    }
}
