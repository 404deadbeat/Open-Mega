using OpenMega.Core.Artwork;
using OpenMega.Core.Services;
using OpenMega.Core.Emulation;
using OpenMega.Core.Models;

namespace OpenMega.App.Services;

/// <summary>What to start a game with: cheats from a RetroArch cheat list, and a patch file.</summary>
public sealed record LaunchExtras(string? CheatSource, IReadOnlyList<int> Cheats, string? Patch)
{
    public static readonly LaunchExtras None = new(null, [], null);
}

/// <summary>
/// Cheats and patches for the Start screen: finds them for a game, and remembers each player's choices.
/// Cheats and patches need RetroArch (other emulators have their own ways).
/// </summary>
public sealed class GameExtras(ISettingsStore settings, EmulatorRegistry emulators)
{
    public static readonly string[] PatchExtensions = [".ips", ".bps", ".ups"];

    /// <summary>
    /// RetroArch's folder (its cheat lists) when the game's system plays in RetroArch, or in O-Mega's player
    /// (which applies cheats and patches itself); else null.
    /// </summary>
    public string? RetroArchDir(string systemId) => emulators.For(systemId) switch
    {
        { IsRetroArch: true } e => Path.GetDirectoryName(e.Program),
        { IsBuiltIn: true } => emulators.Load().FirstOrDefault(e => e.IsRetroArch && File.Exists(e.Program)) is { } ra
            ? Path.GetDirectoryName(ra.Program) : null,
        _ => null,
    };

    /// <summary>The cheat list for a game, or null.</summary>
    public string? CheatList(Game g)
    {
        if (RetroArchDir(g.SystemId) is not { } ra) return null;
        var region = g.FilePath is { } f ? GameArt.FromFileTitle(Path.GetFileNameWithoutExtension(f)).Region : null;
        return CheatFiles.Find(Path.Combine(ra, "cheats"), g.SystemId, g.Title, region);
    }

    /// <summary>Patch files next to the game (named like it, or in a "Patches" folder beside it).</summary>
    public List<string> PatchesNear(Game g)
    {
        if (g.FilePath is not { } rom || Path.GetDirectoryName(rom) is not { } dir || !Directory.Exists(dir)) return [];
        var name = Path.GetFileNameWithoutExtension(rom);
        var found = Directory.EnumerateFiles(dir)
            .Where(p => IsPatch(p) && Path.GetFileName(p).StartsWith(name, StringComparison.OrdinalIgnoreCase));
        foreach (var sub in new[] { "Patches", "patches", name })
            if (Directory.Exists(Path.Combine(dir, sub)))
                found = found.Concat(Directory.EnumerateFiles(Path.Combine(dir, sub)).Where(IsPatch));
        return found.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool IsPatch(string path) => PatchExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>A player's choices for a game (cheats that are on, patch), checked against what's there now.</summary>
    public LaunchExtras Load(long profileId, Game g)
    {
        var source = CheatList(g);
        var cheats = source != null && settings.Get(ISettingsStore.GlobalScope, Key(profileId, g, "cheats")) is { Length: > 0 } c
            ? c.Split(',').Select(s => int.TryParse(s, out var i) ? i : -1).Where(i => i >= 0).ToList()
            : [];
        var patch = settings.Get(ISettingsStore.GlobalScope, Key(profileId, g, "patch")) is { Length: > 0 } p && File.Exists(p) ? p : null;
        return new LaunchExtras(source, cheats, patch);
    }

    public void SaveCheats(long profileId, Game g, IEnumerable<int> on) =>
        settings.Set(ISettingsStore.GlobalScope, Key(profileId, g, "cheats"), string.Join(",", on.Order()));

    public void SavePatch(long profileId, Game g, string? patch) =>
        settings.Set(ISettingsStore.GlobalScope, Key(profileId, g, "patch"), patch ?? "");

    private static string Key(long profileId, Game g, string what) => $"game.{g.Id}.player{profileId}.{what}";
}
