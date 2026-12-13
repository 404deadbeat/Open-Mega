using System.Collections.Concurrent;
using System.Runtime.Versioning;
using OpenMega.Hardware;

namespace OpenMega.App.Input;

/// <summary>
/// Turns controllers plugged into the Remix's Element Module into OpenMega pads.
/// N64 layout → menu buttons: A select · B back · Z favorite · Start hardware · L/R sections ·
/// D-pad or stick to move.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RemixPadSource
{
    private const int StickThreshold = 40; // N64 sticks reach roughly ±80
    private readonly RemixLink _link;
    private readonly ConcurrentDictionary<int, ushort> _pads = new();
    private readonly ConcurrentDictionary<int, RemixPadState> _raw = new(); // as read, for games in O-Mega's player

    public RemixPadSource(RemixLink link)
    {
        _link = link;
        link.PadState += OnPad;
        link.Changed += Prune;
    }

    public int Count => _pads.Count;

    public IReadOnlyList<(int Slot, ushort Buttons)> Snapshot() =>
        _pads.Select(kv => (kv.Key, kv.Value)).ToList();

    private void OnPad(RemixPadState s)
    {
        _raw[s.Port] = s;
        if (s.IsSnes) { _pads[s.Port] = FromSnes(s.Snes); return; }
        ushort b = 0;
        if (s.A) b |= GamepadInput.Buttons.A;
        if (s.B) b |= GamepadInput.Buttons.B;
        if (s.Z) b |= GamepadInput.Buttons.Y;
        if (s.CLeft) b |= GamepadInput.Buttons.X; // C-Left sits where X does on a modern pad
        if (s.Start) b |= GamepadInput.Buttons.Start;
        if (s.L) b |= GamepadInput.Buttons.LB;
        if (s.R) b |= GamepadInput.Buttons.RB;
        if (s.DUp || s.StickY > StickThreshold) b |= GamepadInput.Buttons.Up;
        if (s.DDown || s.StickY < -StickThreshold) b |= GamepadInput.Buttons.Down;
        if (s.DLeft || s.StickX < -StickThreshold) b |= GamepadInput.Buttons.Left;
        if (s.DRight || s.StickX > StickThreshold) b |= GamepadInput.Buttons.Right;
        _pads[s.Port] = b;
    }

    /// <summary>The Remix's controllers as games in O-Mega's player see them, in port order.</summary>
    /// <param name="stickAsDpad">The N64 stick also works the d-pad (systems whose games use the d-pad).</param>
    public List<OpenMega.Libretro.PadState> ForGame(bool stickAsDpad) =>
        _raw.OrderBy(kv => kv.Key).Select(kv => ForGame(kv.Value, stickAsDpad)).ToList();

    /// <summary>The same, with each controller's port (for its profile).</summary>
    /// <param name="remap">Each controller's own button choices (Controllers screen), applied first.</param>
    public List<(int Port, OpenMega.Libretro.PadState Pad)> ForGameByPort(bool stickAsDpad, Func<RemixPadState, RemixPadState>? remap = null) =>
        _raw.OrderBy(kv => kv.Key).Select(kv => (kv.Key, ForGame(remap?.Invoke(kv.Value) ?? kv.Value, stickAsDpad))).ToList();

    /// <summary>The controllers plugged into the module now, in port order, as last read.</summary>
    public List<RemixPadState> Pads => _raw.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();

    /// <summary>
    /// One Remix controller → the libretro pad, laid out as RetroArch's N64 cores expect (as O-Mega sends
    /// RetroArch games): A → B, B → Y, Z → L2, C buttons on the right stick, the stick on the left stick.
    /// A SNES pad's buttons are already in the libretro pad's order.
    /// </summary>
    public static OpenMega.Libretro.PadState ForGame(RemixPadState s, bool stickAsDpad)
    {
        // The Polymega button opens O-Mega's game menu, so the game never sees it.
        if (s.IsSnes) return new((OpenMega.Libretro.PadButtons)(ushort)(s.Snes & ~SnesButtons.Polymega));
        var b = OpenMega.Libretro.PadButtons.None;
        void Set(bool on, OpenMega.Libretro.PadButtons to) { if (on) b |= to; }
        Set(s.A, OpenMega.Libretro.PadButtons.B);
        Set(s.B, OpenMega.Libretro.PadButtons.Y);
        Set(s.Z, OpenMega.Libretro.PadButtons.L2);
        Set(s.L, OpenMega.Libretro.PadButtons.L);
        Set(s.R, OpenMega.Libretro.PadButtons.R);
        Set(s.Start, OpenMega.Libretro.PadButtons.Start);
        Set(s.DUp || (stickAsDpad && s.StickY > StickThreshold), OpenMega.Libretro.PadButtons.Up);
        Set(s.DDown || (stickAsDpad && s.StickY < -StickThreshold), OpenMega.Libretro.PadButtons.Down);
        Set(s.DLeft || (stickAsDpad && s.StickX < -StickThreshold), OpenMega.Libretro.PadButtons.Left);
        Set(s.DRight || (stickAsDpad && s.StickX > StickThreshold), OpenMega.Libretro.PadButtons.Right);
        // N64 stick ≈ ±80, up positive; libretro ±32767, down positive.
        static short Axis(int v) => (short)Math.Clamp(v * 410, -32767, 32767);
        var cx = (short)((s.CRight ? 32767 : 0) - (s.CLeft ? 32767 : 0));
        var cy = (short)((s.CDown ? 32767 : 0) - (s.CUp ? 32767 : 0));
        return new(b, Axis(s.StickX), Axis(-s.StickY), cx, cy);
    }

    /// <summary>SNES pad → menu buttons, by name: A select · B back · X · Y · Start · Select = View · L/R sections.</summary>
    private static ushort FromSnes(SnesButtons s)
    {
        ushort b = 0;
        void Map(SnesButtons snes, ushort pad) { if (s.HasFlag(snes)) b |= pad; }
        Map(SnesButtons.A, GamepadInput.Buttons.A);
        Map(SnesButtons.B, GamepadInput.Buttons.B);
        Map(SnesButtons.X, GamepadInput.Buttons.X);
        Map(SnesButtons.Y, GamepadInput.Buttons.Y);
        Map(SnesButtons.Start, GamepadInput.Buttons.Start);
        Map(SnesButtons.Select, GamepadInput.Buttons.View);
        Map(SnesButtons.L, GamepadInput.Buttons.LB);
        Map(SnesButtons.R, GamepadInput.Buttons.RB);
        Map(SnesButtons.Up, GamepadInput.Buttons.Up);
        Map(SnesButtons.Down, GamepadInput.Buttons.Down);
        Map(SnesButtons.Left, GamepadInput.Buttons.Left);
        Map(SnesButtons.Right, GamepadInput.Buttons.Right);
        Map(SnesButtons.Polymega, GamepadInput.Buttons.Guide);
        return b;
    }

    private void Prune()
    {
        if (!_link.IsOpen) { _pads.Clear(); _raw.Clear(); return; }
        foreach (var port in _pads.Keys)
            if (!_link.ConnectedPorts.Contains(port)) _pads.TryRemove(port, out _);
        foreach (var port in _raw.Keys)
            if (!_link.ConnectedPorts.Contains(port)) _raw.TryRemove(port, out _);
    }
}
