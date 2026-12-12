using Avalonia.Input;
using OpenMega.Core.Models;
using OpenMega.Core.Services;

namespace OpenMega.App.Input;

/// <summary>
/// Keyboard → InputAction map, saved in settings as "Up=Up,W;Down=Down,S;…".
/// Arrow keys, Enter and Escape always work as a fallback, so a bad rebind can't lock you out.
/// </summary>
public sealed class KeyBindings(ISettingsStore settings)
{
    public const string SettingKey = "input.keyboard";

    /// <summary>Actions shown on the Controls screen, in display order, with friendly names.</summary>
    public static readonly IReadOnlyList<(InputAction Action, string Name)> Actions =
    [
        (InputAction.Up, "Up"),
        (InputAction.Down, "Down"),
        (InputAction.Left, "Left"),
        (InputAction.Right, "Right"),
        (InputAction.Confirm, "Select / Play (A)"),
        (InputAction.Back, "Back (B)"),
        (InputAction.Favorite, "Favorite (Y)"),
        (InputAction.PreviousSection, "Previous section (LB)"),
        (InputAction.NextSection, "Next section (RB)"),
        (InputAction.Menu, "Hardware Center (Start)"),
        (InputAction.AddGames, "Add Games (View)"),
        (InputAction.Save, "Save cart / disc to this PC (X)"),
        (InputAction.GameMenu, "In-game menu (Right + Start)"),
    ];

    private static readonly Dictionary<InputAction, Key[]> Defaults = new()
    {
        [InputAction.Up] = [Key.Up, Key.W],
        [InputAction.Down] = [Key.Down, Key.S],
        [InputAction.Left] = [Key.Left, Key.A],
        [InputAction.Right] = [Key.Right, Key.D],
        [InputAction.Confirm] = [Key.Enter, Key.Space],
        [InputAction.Back] = [Key.Escape, Key.Back, Key.B],
        [InputAction.Favorite] = [Key.F, Key.Y],
        [InputAction.PreviousSection] = [Key.Q, Key.PageUp],
        [InputAction.NextSection] = [Key.E, Key.PageDown, Key.Tab],
        [InputAction.Menu] = [Key.M, Key.F1],
        [InputAction.AddGames] = [Key.G, Key.F2],
        [InputAction.Save] = [Key.X],
        [InputAction.GameMenu] = [Key.F10],
    };

    private static readonly Dictionary<Key, InputAction> Fallback = new()
    {
        [Key.Up] = InputAction.Up, [Key.Down] = InputAction.Down,
        [Key.Left] = InputAction.Left, [Key.Right] = InputAction.Right,
        [Key.Enter] = InputAction.Confirm, [Key.Escape] = InputAction.Back,
    };

    /// <summary>Keys that can't be bound (window functions).</summary>
    public static bool IsReserved(Key k) => k is Key.F11 or Key.None or Key.LWin or Key.RWin;

    private Dictionary<InputAction, List<Key>> _map = Load(settings);

    public IReadOnlyList<Key> KeysFor(InputAction a) => _map.TryGetValue(a, out var l) ? l : [];

    public InputAction? Lookup(Key key)
    {
        foreach (var (a, keys) in _map)
            if (keys.Contains(key)) return a;
        return Fallback.TryGetValue(key, out var f) ? f : null;
    }

    /// <summary>Makes <paramref name="key"/> the only key for <paramref name="action"/>. Returns the action it was taken from, if any.</summary>
    public InputAction? Bind(InputAction action, Key key)
    {
        InputAction? stolen = null;
        foreach (var (a, keys) in _map)
            if (a != action && keys.Remove(key)) stolen = a;
        _map[action] = [key];
        Save();
        return stolen;
    }

    public void ResetToDefaults()
    {
        _map = Defaults.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
        Save();
    }

    public static string Describe(IEnumerable<Key> keys)
    {
        var names = keys.Select(Name).ToList();
        return names.Count == 0 ? "Not set" : string.Join("  ·  ", names);
    }

    public static string Name(Key k) => k switch
    {
        Key.Back => "Backspace",
        Key.Enter => "Enter",
        Key.Escape => "Esc",
        Key.PageUp => "Page Up",
        Key.PageDown => "Page Down",
        Key.Up => "↑", Key.Down => "↓", Key.Left => "←", Key.Right => "→",
        >= Key.D0 and <= Key.D9 => ((int)(k - Key.D0)).ToString(),
        _ => k.ToString(),
    };

    private void Save() =>
        settings.Set(ISettingsStore.GlobalScope, SettingKey,
            string.Join(";", _map.Select(kv => $"{kv.Key}={string.Join(",", kv.Value)}")));

    private static Dictionary<InputAction, List<Key>> Load(ISettingsStore settings)
    {
        var map = Defaults.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
        var raw = settings.Get(ISettingsStore.GlobalScope, SettingKey);
        if (string.IsNullOrEmpty(raw)) return map;
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2 || !Enum.TryParse<InputAction>(kv[0], out var a)) continue;
            map[a] = kv[1].Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => Enum.TryParse<Key>(s, out var k) ? k : Key.None)
                .Where(k => k != Key.None).ToList();
        }
        return map;
    }
}
