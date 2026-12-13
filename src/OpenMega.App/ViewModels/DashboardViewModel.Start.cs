using OpenMega.App.Services;
using OpenMega.Core.Emulation;

namespace OpenMega.App.ViewModels;

/// <summary>
/// A on a game: the Start screen. Start Game, Select Cheat Codes (from RetroArch's cheat list for
/// the game) and Select Patch (a patch file applied as the game loads; the game file isn't changed).
/// Each player's choices are remembered per game.
/// </summary>
public partial class DashboardViewModel
{
    /// <summary>Finds cheats and patches, and remembers choices (set by the main view model).</summary>
    public GameExtras? Extras { get; set; }

    /// <summary>Opens a file picker for a patch file (set by the view).</summary>
    public Func<Task<string?>>? PickPatch { get; set; }

    /// <summary>B in a sub-list goes back to the Start screen instead of closing.</summary>
    private Action? _optionsBack;

    private const string ListHint = "A choose · ↑↓ move · B back";

    private void OpenStart(GameTileViewModel g, int focus = 0)
    {
        if (Extras is not { } extras) { PlayRequested?.Invoke(g.Entry.Game); return; }
        var game = g.Entry.Game;
        var x = extras.Load(ProfileId, game);
        var retroArch = extras.RetroArchDir(game.SystemId) != null;

        _optionsBack = null;
        _askingEject = false;
        _confirmDelete = false;
        GameOptionsTitle = g.Title;
        GameOptionsHint = ListHint;
        GameOptionsNote = retroArch ? null : "Cheats and patches work when this system plays in RetroArch or O-Mega's player.";
        GameOptions.Clear();
        GameOptions.Add(new ChoiceViewModel("Start Game", Summary(x), () => { CloseGameOptions(); PlayRequested?.Invoke(game); }));
        if (retroArch)
        {
            GameOptions.Add(new ChoiceViewModel("Select Cheat Codes",
                x.CheatSource is null ? "None found for this game" : x.Cheats.Count == 0 ? "All off" : $"{x.Cheats.Count} on",
                () => OpenCheats(g)));
            GameOptions.Add(new ChoiceViewModel("Select Patch", x.Patch is { } p ? Path.GetFileName(p) : "None", () => OpenPatches(g)));
        }
        GameOptions.Add(new ChoiceViewModel("Cancel", null, CloseGameOptions));
        GameOptionIndex = -1;
        GameOptionIndex = Math.Clamp(focus, 0, GameOptions.Count - 1);
        IsGameOptionsOpen = true;
    }

    private static string? Summary(LaunchExtras x)
    {
        var parts = new List<string>();
        if (x.Cheats.Count > 0) parts.Add(x.Cheats.Count == 1 ? "1 cheat" : $"{x.Cheats.Count} cheats");
        if (x.Patch is { } p) parts.Add("patched: " + Path.GetFileNameWithoutExtension(p));
        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }

    private void OpenCheats(GameTileViewModel g)
    {
        if (Extras is not { } extras) return;
        var game = g.Entry.Game;
        var x = extras.Load(ProfileId, game);
        if (x.CheatSource is not { } source)
        {
            GameOptionsNote = "RetroArch's cheat list has nothing for this game.";
            return;
        }
        List<Cheat> cheats;
        try { cheats = CheatFiles.Read(source); }
        catch (IOException e) { GameOptionsNote = "Couldn't read the cheat list: " + e.Message; return; }
        if (cheats.Count == 0) { GameOptionsNote = "The cheat list for this game is empty."; return; }

        var on = x.Cheats.ToHashSet();
        _optionsBack = () => OpenStart(g, 1);
        GameOptionsTitle = "Cheat Codes";
        GameOptionsHint = "A on/off · ↑↓ move · LB/RB page · B done";
        GameOptionsNote = $"{Path.GetFileNameWithoutExtension(source)} · some cheats can freeze a game, so turn on a few at a time.";
        GameOptions.Clear();
        GameOptions.Add(new ChoiceViewModel("Done", null, () => OpenStart(g, 1)));
        GameOptions.Add(new ChoiceViewModel("Turn all off", null, () =>
        {
            on.Clear();
            extras.SaveCheats(ProfileId, game, on);
            foreach (var c in GameOptions.Skip(2)) c.Detail = null;
        }));
        foreach (var cheat in cheats)
        {
            ChoiceViewModel? item = null;
            item = new ChoiceViewModel(cheat.Description, on.Contains(cheat.Index) ? "ON" : null, () =>
            {
                if (!on.Remove(cheat.Index)) on.Add(cheat.Index);
                item!.Detail = on.Contains(cheat.Index) ? "ON" : null;
                extras.SaveCheats(ProfileId, game, on);
            });
            GameOptions.Add(item);
        }
        GameOptionIndex = -1;
        GameOptionIndex = 0;
    }

    private void OpenPatches(GameTileViewModel g)
    {
        if (Extras is not { } extras) return;
        var game = g.Entry.Game;
        var current = extras.Load(ProfileId, game).Patch;
        var found = extras.PatchesNear(game);
        if (current != null && !found.Contains(current, StringComparer.OrdinalIgnoreCase)) found.Insert(0, current);

        void Use(string? patch)
        {
            extras.SavePatch(ProfileId, game, patch);
            OpenStart(g, 2);
        }

        _optionsBack = () => OpenStart(g, 2);
        GameOptionsTitle = "Patch";
        GameOptionsHint = ListHint;
        GameOptionsNote = found.Count == 0
            ? "No patch files next to this game. Put .ips, .bps or .ups files beside it (or in a \"Patches\" folder), or choose one."
            : "The patch is applied as the game starts; the game file itself isn't changed.";
        GameOptions.Clear();
        GameOptions.Add(new ChoiceViewModel("None", current is null ? "✓" : null, () => Use(null)));
        foreach (var p in found)
            GameOptions.Add(new ChoiceViewModel(Path.GetFileName(p), string.Equals(p, current, StringComparison.OrdinalIgnoreCase) ? "✓" : null, () => Use(p)));
        if (PickPatch is { } pick)
            GameOptions.Add(new ChoiceViewModel("Choose a patch file…", "Any .ips, .bps or .ups", async () =>
            {
                if (await pick() is not { } file) return;
                if (!GameExtras.IsPatch(file)) { GameOptionsNote = "That isn't an .ips, .bps or .ups patch."; return; }
                Use(file);
            }));
        GameOptionIndex = -1;
        GameOptionIndex = 0;
        IsGameOptionsOpen = true;
    }
}
