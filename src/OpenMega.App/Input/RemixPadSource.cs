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
        if (!_link.IsOpen) { _pads.Clear(); return; }
        foreach (var port in _pads.Keys)
            if (!_link.ConnectedPorts.Contains(port)) _pads.TryRemove(port, out _);
    }
}
