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

    private void Prune()
    {
        if (!_link.IsOpen) { _pads.Clear(); return; }
        foreach (var port in _pads.Keys)
            if (!_link.ConnectedPorts.Contains(port)) _pads.TryRemove(port, out _);
    }
}
