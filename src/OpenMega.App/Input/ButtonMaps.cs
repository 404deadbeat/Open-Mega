namespace OpenMega.App.Input;

/// <summary>One button on a controller: its name and its bit in that controller's reading.</summary>
public sealed record PadButton(string Name, int Bit);

/// <summary>
/// Each controller's buttons, and changing what they do in games. Readings are ints:
/// Xbox-style: XInput's button bits, plus LT (bit 16) and RT (bit 17).
/// N64: the Remix's first button byte × 256 + its second. SNES: the Remix's SNES bits.
/// </summary>
public static class ButtonMaps
{
    public const int LeftTrigger = 1 << 16, RightTrigger = 1 << 17;

    public static readonly PadButton[] Xbox =
    [
        new("A", 0x1000), new("B", 0x2000), new("X", 0x4000), new("Y", 0x8000),
        new("LB", 0x0100), new("RB", 0x0200), new("LT", LeftTrigger), new("RT", RightTrigger),
        new("View (Back)", 0x0020), new("Menu (Start)", 0x0010), new("Left stick click", 0x0040), new("Right stick click", 0x0080),
        new("D-pad up", 0x0001), new("D-pad down", 0x0002), new("D-pad left", 0x0004), new("D-pad right", 0x0008),
    ];

    public static readonly PadButton[] N64 =
    [
        new("A", 0x8000), new("B", 0x4000), new("Z", 0x2000), new("Start", 0x1000),
        new("L", 0x0020), new("R", 0x0010),
        new("C-up", 0x0008), new("C-down", 0x0004), new("C-left", 0x0002), new("C-right", 0x0001),
        new("D-pad up", 0x0800), new("D-pad down", 0x0400), new("D-pad left", 0x0200), new("D-pad right", 0x0100),
    ];

    public static readonly PadButton[] Snes =
    [
        new("A", 1 << 8), new("B", 1 << 0), new("X", 1 << 9), new("Y", 1 << 1),
        new("L", 1 << 10), new("R", 1 << 11), new("Select", 1 << 2), new("Start", 1 << 3),
        new("D-pad up", 1 << 4), new("D-pad down", 1 << 5), new("D-pad left", 1 << 6), new("D-pad right", 1 << 7),
    ];

    /// <summary>"xbox", "n64" or "snes".</summary>
    public static PadButton[] For(string kind) => kind switch { "n64" => N64, "snes" => Snes, _ => Xbox };

    /// <summary>
    /// <paramref name="pressed"/> with each listed button doing what <paramref name="map"/> says (button bit → the bit
    /// it acts as, 0 for nothing). Buttons not in the list (the Guide, the Polymega button) pass through.
    /// </summary>
    public static int Remap(int pressed, PadButton[] buttons, IReadOnlyDictionary<int, int>? map)
    {
        if (map is null || map.Count == 0) return pressed;
        var listed = 0;
        foreach (var b in buttons) listed |= b.Bit;
        var result = pressed & ~listed;
        foreach (var b in buttons)
            if ((pressed & b.Bit) != 0) result |= map.TryGetValue(b.Bit, out var to) ? to : b.Bit;
        return result;
    }

    /// <summary>A PC controller's reading with its triggers as buttons.</summary>
    public static int Bits(GamepadInput.GamePad p) => p.Buttons | (p.LeftTrigger ? LeftTrigger : 0) | (p.RightTrigger ? RightTrigger : 0);

    public static GamepadInput.GamePad Apply(GamepadInput.GamePad p, int bits) =>
        p with { Buttons = (ushort)bits, LeftTrigger = (bits & LeftTrigger) != 0, RightTrigger = (bits & RightTrigger) != 0 };

    public static int Bits(OpenMega.Hardware.RemixPadState s) => s.IsSnes ? (int)s.Snes : s.Buttons1 << 8 | s.Buttons2;

    public static OpenMega.Hardware.RemixPadState Apply(OpenMega.Hardware.RemixPadState s, int bits) => s.IsSnes
        ? s with { Snes = (OpenMega.Hardware.SnesButtons)(ushort)bits }
        : s with { Buttons1 = (byte)(bits >> 8), Buttons2 = (byte)bits };

    /// <summary>Saved as "4096=8192;8192=4096" (button=acts as).</summary>
    public static string Save(IReadOnlyDictionary<int, int> map) => string.Join(";", map.Select(kv => $"{kv.Key}={kv.Value}"));

    public static Dictionary<int, int> Load(string? text)
    {
        var map = new Dictionary<int, int>();
        foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            if (part.Split('=') is [var a, var b] && int.TryParse(a, out var from) && int.TryParse(b, out var to)) map[from] = to;
        return map;
    }
}
