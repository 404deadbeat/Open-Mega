using OpenMega.Core.Models;
using OpenMega.Core.Services;
using OpenMega.Libretro;

namespace OpenMega.App.Input;

/// <summary>A controller's layout in O-Mega's own player.</summary>
public enum PadProfile
{
    /// <summary>Buttons by position, as RetroArch does (the bottom button is the SNES pad's B).</summary>
    Standard,
    /// <summary>Buttons by the letters on them: the A button is the game's A.</summary>
    ByLetter,
    /// <summary>Left and right sticks swapped.</summary>
    LeftHanded,
    /// <summary>The right stick's up and down flipped (camera games).</summary>
    InvertedCamera,
}

/// <summary>Each plugged-in controller's profile and the player order, kept in the settings.</summary>
public sealed class ControllerProfiles(ISettingsStore settings)
{
    public const string OrderKey = "controllers.remixfirst";
    private static string Key(string id) => "controllers.profile." + id;

    /// <summary>A PC controller's id: its XInput slot (0–3), the position Windows gave it.</summary>
    public static string PcId(int slot) => $"pc{slot}";
    /// <summary>A Remix controller's id: the module port it's plugged into.</summary>
    public static string RemixId(int port) => $"remix{port}";

    // Read every frame by the game thread: kept in memory after the first look.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, PadProfile> _known = new();
    private bool? _remixFirst;

    public PadProfile For(string id) => _known.GetOrAdd(id, k =>
        Enum.TryParse<PadProfile>(settings.Get(ISettingsStore.GlobalScope, Key(k)), out var p) ? p : PadProfile.Standard);

    public void Set(string id, PadProfile profile)
    {
        settings.Set(ISettingsStore.GlobalScope, Key(id), profile.ToString());
        _known[id] = profile;
    }

    private static string PlayerKey(string id) => "controllers.player." + id;

    /// <summary>The O-Mega player (profile) this controller belongs to, or null for nobody in particular.</summary>
    public long? PlayerFor(string id) =>
        long.TryParse(settings.Get(ISettingsStore.GlobalScope, PlayerKey(id)), out var p) ? p : null;

    public void SetPlayer(string id, long? player) =>
        settings.Set(ISettingsStore.GlobalScope, PlayerKey(id), player?.ToString() ?? "");

    /// <summary>The Remix's controllers are players 1, 2… and the PC's come after them (the default).</summary>
    public bool RemixFirst
    {
        get => _remixFirst ??= settings.Get(ISettingsStore.GlobalScope, OrderKey) != "false";
        set { settings.Set(ISettingsStore.GlobalScope, OrderKey, value ? "true" : "false"); _remixFirst = value; }
    }

    public static string Name(PadProfile p) => p switch
    {
        PadProfile.ByLetter => "Buttons by letter",
        PadProfile.LeftHanded => "Left-handed",
        PadProfile.InvertedCamera => "Inverted camera",
        _ => "Standard",
    };

    public static string Describe(PadProfile p, bool remix) => p switch
    {
        PadProfile.ByLetter => "The A button is the game's A and B is its B (Nintendo style), instead of going by where the buttons sit.",
        PadProfile.LeftHanded => remix ? "The stick works the camera (C buttons) and the C buttons move." : "The left and right sticks are swapped.",
        PadProfile.InvertedCamera => remix ? "C-Up and C-Down are swapped (look up by pressing down)." : "Pushing the right stick up looks down, as in a flight game.",
        _ => remix ? "As the controller is: the same as on its own console." : "Buttons by where they sit, the way RetroArch lays them out.",
    };

    /// <summary>The profiles a controller can use (a Remix pad's buttons already go by letter).</summary>
    public static PadProfile[] For(bool remix) => remix
        ? [PadProfile.Standard, PadProfile.LeftHanded, PadProfile.InvertedCamera]
        : [PadProfile.Standard, PadProfile.ByLetter, PadProfile.LeftHanded, PadProfile.InvertedCamera];

    /// <summary>A pad as the game will see it with <paramref name="profile"/>.</summary>
    public static PadState Apply(PadState pad, PadProfile profile)
    {
        switch (profile)
        {
            case PadProfile.ByLetter:
                var b = pad.Buttons & ~(PadButtons.A | PadButtons.B | PadButtons.X | PadButtons.Y);
                if (pad.Buttons.HasFlag(PadButtons.A)) b |= PadButtons.B;
                if (pad.Buttons.HasFlag(PadButtons.B)) b |= PadButtons.A;
                if (pad.Buttons.HasFlag(PadButtons.X)) b |= PadButtons.Y;
                if (pad.Buttons.HasFlag(PadButtons.Y)) b |= PadButtons.X;
                return pad with { Buttons = b };
            case PadProfile.LeftHanded:
                return pad with { LeftX = pad.RightX, LeftY = pad.RightY, RightX = pad.LeftX, RightY = pad.LeftY };
            case PadProfile.InvertedCamera:
                return pad with { RightY = pad.RightY == short.MinValue ? short.MaxValue : (short)-pad.RightY };
            default:
                return pad;
        }
    }
}
