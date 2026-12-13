using System.Runtime.InteropServices;
using Avalonia.Threading;
using OpenMega.Core.Models;
using OpenMega.Core.Services;

namespace OpenMega.App.Input;

/// <summary>
/// Controller support through Windows XInput (Xbox controllers and pads in XInput / "X" mode).
/// Polls on the UI thread; held directions repeat like a keyboard.
/// </summary>
public sealed class GamepadInput : IDisposable
{
    public const string SwapABKey = "input.swapab";

    private const ushort DpadUp = 0x0001, DpadDown = 0x0002, DpadLeft = 0x0004, DpadRight = 0x0008,
        Start = 0x0010, View = 0x0020, LB = 0x0100, RB = 0x0200, Guide = 0x0400, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;
    private const short StickThreshold = 16000;
    private static readonly TimeSpan RepeatDelay = TimeSpan.FromMilliseconds(380);
    private static readonly TimeSpan RepeatRate = TimeSpan.FromMilliseconds(110);

    private readonly ISettingsStore _settings;
    private readonly DispatcherTimer _timer;
    private readonly ushort[] _previous = new ushort[16];
    private readonly bool[] _connected = new bool[4];
    private readonly Dictionary<InputAction, DateTime> _nextRepeat = [];
    private DateTime _nextProbe = DateTime.MinValue;
    private bool _available = OperatingSystem.IsWindows();

    public event Action<InputAction>? Input;
    /// <summary>The right stick, up/down (-1 down … 1 up), every poll while it's pushed: scrolls long screens.</summary>
    public event Action<double>? Scroll;
    /// <summary>Raised when a controller connects or disconnects; the argument is how many are connected.</summary>
    public event Action<int>? ConnectionChanged;

    public int ConnectedCount => _connected.Count(c => c);
    public bool SwapAB => _settings.Get(ISettingsStore.GlobalScope, SwapABKey) == "true";
    private bool _swap;
    private bool _announced;

    public GamepadInput(ISettingsStore settings)
    {
        _settings = settings;
        _swap = SwapAB;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Input, (_, _) => Poll());
        _timer.Start();
    }

    public void SetSwapAB(bool swap)
    {
        _settings.Set(ISettingsStore.GlobalScope, SwapABKey, swap ? "true" : "false");
        _swap = swap;
    }

    private void Poll()
    {
        var now = DateTime.UtcNow;
        // XInputGetState on an empty slot is slow, so empty slots are only probed every 2 s.
        var probe = now >= _nextProbe;
        if (probe) _nextProbe = now.AddSeconds(2);
        var before = ConnectedCount;

        ushort combined = 0;
        double scroll = 0;
        var ignored = IgnoredSlots?.Invoke() ?? [];
        for (uint i = 0; i < 4 && _available; i++)
        {
            // O-Mega's own virtual controllers (Remix pads passed to a game): their presses already count.
            if (ignored.Contains((int)i)) { _connected[i] = false; _previous[i] = 0; continue; }
            if (!_connected[i] && !probe) continue;
            XInputState s;
            uint r;
            try { r = XInputGetState(i, out s); }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { _available = false; break; }

            if (r != 0) { _connected[i] = false; _previous[i] = 0; continue; }
            _connected[i] = true;

            var buttons = s.Gamepad.Buttons;
            // Left stick acts as a d-pad.
            if (s.Gamepad.ThumbLY > StickThreshold) buttons |= DpadUp;
            if (s.Gamepad.ThumbLY < -StickThreshold) buttons |= DpadDown;
            if (s.Gamepad.ThumbLX < -StickThreshold) buttons |= DpadLeft;
            if (s.Gamepad.ThumbLX > StickThreshold) buttons |= DpadRight;
            // Right stick up/down: scrolling (past a dead zone).
            var ry = s.Gamepad.ThumbRY / 32767.0;
            if (Math.Abs(ry) > 0.25 && Math.Abs(ry) > Math.Abs(scroll)) scroll = ry;
            combined |= Handle((int)i, buttons, now);
        }
        if (scroll != 0) Scroll?.Invoke(scroll);

        // Controllers from other sources (the Remix's module ports), already in XInput button layout.
        if (ExternalSource?.Invoke() is { } external)
        {
            var seen = new HashSet<int>();
            foreach (var (slot, buttons) in external)
            {
                var idx = 4 + Math.Clamp(slot, 0, 11);
                seen.Add(idx);
                combined |= Handle(idx, buttons, now);
            }
            for (var idx = 4; idx < _previous.Length; idx++) if (!seen.Contains(idx)) _previous[idx] = 0;
        }

        // Held directions repeat.
        foreach (var (bit, action) in Directions)
        {
            if ((combined & bit) == 0) { _nextRepeat.Remove(action); continue; }
            if (_nextRepeat.TryGetValue(action, out var t) && now >= t)
            {
                Fire(action);
                _nextRepeat[action] = now + RepeatRate;
            }
        }

        // The first probe just finds what was already plugged in; only later changes are announced.
        if (ConnectedCount != before && _announced) ConnectionChanged?.Invoke(ConnectedCount);
        if (probe) _announced = true;
    }

    private static readonly (ushort Bit, InputAction Action)[] Directions =
    [
        (DpadUp, InputAction.Up), (DpadDown, InputAction.Down), (DpadLeft, InputAction.Left), (DpadRight, InputAction.Right),
    ];

    /// <summary>Fires actions for buttons newly pressed on pad <paramref name="idx"/>; returns its buttons.</summary>
    private ushort Handle(int idx, ushort buttons, DateTime now)
    {
        var pressed = (ushort)(buttons & ~_previous[idx]);
        _previous[idx] = buttons;
        if (pressed != 0 && Environment.GetEnvironmentVariable("OPENMEGA_PADLOG") is { Length: > 0 } padLog)
            File.AppendAllText(padLog, $"{DateTime.Now:HH:mm:ss.fff} pad {idx} pressed {pressed:X4} (now {buttons:X4})\n");

        // A menu button (the Polymega button on Polymega's SNES pad): the in-game menu.
        if ((pressed & Guide) != 0)
        {
            Fire(InputAction.GameMenu);
            return buttons;
        }

        // D-pad Right + Start together: the in-game menu (instead of their usual actions).
        const ushort combo = DpadRight | Start;
        if ((buttons & combo) == combo && (pressed & combo) != 0)
        {
            Fire(InputAction.GameMenu);
            return buttons;
        }

        if ((pressed & A) != 0) Fire(_swap ? InputAction.Back : InputAction.Confirm);
        if ((pressed & B) != 0) Fire(_swap ? InputAction.Confirm : InputAction.Back);
        if ((pressed & Y) != 0) Fire(InputAction.Favorite);
        if ((pressed & X) != 0) Fire(InputAction.Save);
        if ((pressed & LB) != 0) Fire(InputAction.PreviousSection);
        if ((pressed & RB) != 0) Fire(InputAction.NextSection);
        if ((pressed & Start) != 0) Fire(InputAction.Menu);
        if ((pressed & View) != 0) Fire(InputAction.AddGames);
        foreach (var (bit, action) in Directions)
            if ((pressed & bit) != 0) { Fire(action); _nextRepeat[action] = now + RepeatDelay; }
        return buttons;
    }

    /// <summary>XInput button bits, for sources that translate other controllers into this layout.</summary>
    public static class Buttons
    {
        public const ushort Up = DpadUp, Down = DpadDown, Left = DpadLeft, Right = DpadRight,
            Start = GamepadInput.Start, View = GamepadInput.View, LB = GamepadInput.LB, RB = GamepadInput.RB, Guide = GamepadInput.Guide,
            A = GamepadInput.A, B = GamepadInput.B, X = GamepadInput.X, Y = GamepadInput.Y;
    }

    /// <summary>One player's controller for a game.</summary>
    /// <param name="ByName">True for Remix pads, whose buttons are already named like a SNES pad (A on the right);
    /// false for Xbox-style pads, which games use by position (the bottom button is the SNES pad's B).</param>
    /// <summary>
    /// A controller for a game: its buttons, the d-pad directions its left stick points (StickDpad), and its sticks
    /// (XInput range: up is positive).
    /// </summary>
    public readonly record struct GamePad(ushort Buttons, bool LeftTrigger, bool RightTrigger, bool ByName,
        ushort StickDpad = 0, short LeftX = 0, short LeftY = 0, short RightX = 0, short RightY = 0, int Slot = -1);

    /// <summary>
    /// The controllers in player order, read right now (any thread; O-Mega's player calls it every frame):
    /// the PC's controllers first, then the pads in the Remix's ports.
    /// </summary>
    /// <param name="withExternal">Include the extra controllers (ExternalSource) at the end, as buttons only.</param>
    public List<GamePad> ReadForGame(bool withExternal = true)
    {
        var pads = new List<GamePad>(4);
        var ignored = IgnoredSlots?.Invoke() ?? [];
        for (uint i = 0; i < 4 && _available; i++)
        {
            if (!_connected[i] || ignored.Contains((int)i)) continue;
            try { if (XInputGetState(i, out var s) != 0) continue; else pads.Add(FromXInput(s.Gamepad) with { Slot = (int)i }); }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { break; }
        }
        if (withExternal && ExternalSource?.Invoke() is { } external)
            foreach (var (_, buttons) in external.OrderBy(p => p.Slot)) pads.Add(new GamePad(buttons, false, false, true));
        return pads;
    }

    private static GamePad FromXInput(XInputGamepad g)
    {
        ushort stick = 0;
        if (g.ThumbLY > StickThreshold) stick |= DpadUp;
        if (g.ThumbLY < -StickThreshold) stick |= DpadDown;
        if (g.ThumbLX < -StickThreshold) stick |= DpadLeft;
        if (g.ThumbLX > StickThreshold) stick |= DpadRight;
        return new GamePad(g.Buttons, g.LeftTrigger > 100, g.RightTrigger > 100, false, stick, g.ThumbLX, g.ThumbLY, g.ThumbRX, g.ThumbRY);
    }

    /// <summary>Extra controllers polled every tick: (slot, XInput-layout buttons).</summary>
    public Func<IReadOnlyList<(int Slot, ushort Buttons)>>? ExternalSource { get; set; }

    /// <summary>XInput slots to leave alone (O-Mega's virtual controllers for the Remix pads).</summary>
    public Func<IReadOnlyList<int>>? IgnoredSlots { get; set; }

    private void Fire(InputAction a) => Input?.Invoke(a);

    public void Dispose() => _timer.Stop();

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short ThumbLX, ThumbLY, ThumbRX, ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepad Gamepad;
    }

    /// <summary>Sets a PC controller's motors (XInput user index; 0..65535 each: the left motor is the strong one).</summary>
    public static void SetRumble(int slot, ushort strong, ushort weak)
    {
        if (slot is < 0 or > 3) return;
        var v = new XInputVibration { LeftMotor = strong, RightMotor = weak };
        try { XInputSetState((uint)slot, ref v); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }

    /// <summary>
    /// True when Windows says the controller in <paramref name="slot"/> is a regular gamepad (not a wheel, arcade
    /// stick, guitar, dance mat…). False when it's something else or Windows can't say.
    /// </summary>
    public static bool IsGamepad(int slot)
    {
        if (slot is < 0 or > 3) return false;
        try { return XInputGetCapabilities((uint)slot, 0, out var c) == 0 && c.SubType == 1; } // XINPUT_DEVSUBTYPE_GAMEPAD
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputCapabilities
    {
        public byte Type, SubType;
        public ushort Flags;
        public XInputGamepad Gamepad;
        public XInputVibration Vibration;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetCapabilities(uint userIndex, uint flags, out XInputCapabilities capabilities);

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputVibration { public ushort LeftMotor, RightMotor; }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputSetState(uint userIndex, ref XInputVibration vibration);

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint userIndex, out XInputState state);
}
