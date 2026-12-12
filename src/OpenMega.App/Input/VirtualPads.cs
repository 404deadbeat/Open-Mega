using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using Nefarius.ViGEm.Client.Targets.Xbox360.Exceptions;
using System.Runtime.InteropServices;
using OpenMega.Core.Emulation;

namespace OpenMega.App.Input;

/// <summary>
/// Remix controllers as virtual Xbox 360 controllers through the ViGEmBus driver, while a game runs.
/// RetroArch (and any other emulator) then reads them like any controller: every frame gets the current
/// state, unlike RetroArch's network remote. Only used when ViGEmBus is installed; otherwise
/// <see cref="TryCreate"/> returns null and the network remote is used.
/// </summary>
public sealed class VirtualPads : IDisposable
{
    private readonly ViGEmClient _client;
    private readonly List<IXbox360Controller> _pads = [];
    private readonly Lock _gate = new();

    private VirtualPads(ViGEmClient client) => _client = client;

    /// <summary>Null when the ViGEmBus driver isn't installed (or can't be opened).</summary>
    public static VirtualPads? TryCreate()
    {
        try { return new VirtualPads(new ViGEmClient()); }
        catch (Exception e) when (e is VigemBusNotFoundException or VigemBusAccessFailedException or VigemBusVersionMismatchException
                                      or DllNotFoundException or BadImageFormatException) { return null; }
    }

    /// <summary>Whether the driver is there, without keeping a connection open.</summary>
    public static bool DriverInstalled()
    {
        using var pads = TryCreate();
        return pads != null;
    }

    /// <summary>The XInput slots (0-3) the virtual controllers took, in player order.</summary>
    public IReadOnlyList<int> Slots { get; private set; } = [];

    /// <summary>The XInput controllers connected right now (before ours are plugged in: the PC's own).</summary>
    public static List<int> ConnectedSlots()
    {
        var slots = new List<int>();
        for (uint i = 0; i < 4; i++) if (XInputGetState(i, out _) == 0) slots.Add((int)i);
        return slots;
    }

    // ───────────── the PC's own controllers, passed through ─────────────
    //
    // The game reads only O-Mega's virtual controllers. Remix pads take the first ones (players 1, 2…),
    // the PC's own XInput controllers the ones after, copied across every millisecond. So when every Remix
    // pad is unplugged the Xbox controller moves up to player 1, and back to after them when one returns.

    private Thread? _router;
    private volatile bool _routing;
    private Func<int>? _remixCount;
    private Func<bool>? _paused;
    private readonly int[] _owner = [-1, -1, -1, -1];      // per virtual pad: the real slot copied into it, or -1
    private readonly uint[] _lastPacket = new uint[4];
    private readonly bool[] _dirty = new bool[4];
    private bool _wasPaused;

    /// <summary>Starts copying the PC's own controllers into the virtual pads after the Remix ones.</summary>
    public void StartRouting(Func<int> remixCount, Func<bool> paused)
    {
        StopRouting();
        _remixCount = remixCount;
        _paused = paused;
        Array.Fill(_owner, -1);
        _routing = true;
        _router = new Thread(Route) { IsBackground = true, Name = "O-Mega controller pass-through", Priority = ThreadPriority.AboveNormal };
        _router.Start();
    }

    public void StopRouting()
    {
        _routing = false;
        _router?.Join(500);
        _router = null;
    }

    private void Route()
    {
        TimeBeginPeriod(1); // 1 ms sleeps, not 15.6
        try
        {
            while (_routing)
            {
                // A virtual pad going away mid-pass (the game ending) must not take O-Mega with it.
                try { RouteOnce(); }
                catch (Exception e) when (e is VigemTargetNotPluggedInException or VigemTargetUninitializedException
                                              or InvalidOperationException or ObjectDisposedException) { }
                Thread.Sleep(1);
            }
        }
        finally { TimeEndPeriod(1); }
    }

    private void RouteOnce()
    {
        lock (_gate)
        {
            if (_pads.Count == 0) return;
            var ours = Slots;
            var first = Math.Clamp(_remixCount?.Invoke() ?? 0, 0, _pads.Count);
            var paused = _paused?.Invoke() ?? false;
            var owners = new[] { -1, -1, -1, -1 };
            var next = first;
            for (uint slot = 0; slot < 4 && next < _pads.Count; slot++)
            {
                if (ours.Contains((int)slot) || XInputGetState(slot, out var s) != 0) continue;
                var k = next++;
                owners[k] = (int)slot;
                var fresh = _owner[k] != slot || _dirty[k] || paused != _wasPaused;
                if (_owner[k] != slot) Log($"player {k + 1}: PC controller (XInput {slot})");
                if (!fresh && _lastPacket[k] == s.PacketNumber) continue;
                _lastPacket[k] = s.PacketNumber;
                _dirty[k] = false;
                if (paused) { Zero(_pads[k]); continue; }   // the game menu is open: the menu has the controllers
                var pad = _pads[k];
                pad.SetButtonsFull(s.Buttons);
                pad.SetSliderValue(Xbox360Slider.LeftTrigger, s.LeftTrigger);
                pad.SetSliderValue(Xbox360Slider.RightTrigger, s.RightTrigger);
                pad.SetAxisValue(Xbox360Axis.LeftThumbX, s.ThumbLX);
                pad.SetAxisValue(Xbox360Axis.LeftThumbY, s.ThumbLY);
                pad.SetAxisValue(Xbox360Axis.RightThumbX, s.ThumbRX);
                pad.SetAxisValue(Xbox360Axis.RightThumbY, s.ThumbRY);
                pad.SubmitReport();
            }
            // A PC controller that moved on (a Remix pad came back, or it was unplugged): let go of its old pad.
            for (var k = 0; k < _pads.Count; k++)
            {
                if (_owner[k] >= 0 && owners[k] < 0)
                {
                    StopRumble(_owner[k]);
                    if (k >= first) Zero(_pads[k]);
                    Log($"player {k + 1}: {(k < first ? "Remix pad" : "no controller")}");
                }
                _owner[k] = owners[k];
            }
            _wasPaused = paused;
        }
    }

    private static void Zero(IXbox360Controller pad)
    {
        pad.SetButtonsFull(0);
        pad.SetSliderValue(Xbox360Slider.LeftTrigger, 0);
        pad.SetSliderValue(Xbox360Slider.RightTrigger, 0);
        pad.SetAxisValue(Xbox360Axis.LeftThumbX, 0);
        pad.SetAxisValue(Xbox360Axis.LeftThumbY, 0);
        pad.SetAxisValue(Xbox360Axis.RightThumbX, 0);
        pad.SetAxisValue(Xbox360Axis.RightThumbY, 0);
        pad.SubmitReport();
    }

    /// <summary>Rumble from the game goes on to the PC controller copied into that pad.</summary>
    private void OnFeedback(int k, Xbox360FeedbackReceivedEventArgs e)
    {
        var slot = Volatile.Read(ref _owner[k]);
        if (slot < 0) return;
        var v = new XInputVibration { Left = (ushort)(e.LargeMotor * 257), Right = (ushort)(e.SmallMotor * 257) };
        XInputSetState((uint)slot, ref v);
    }

    private static void StopRumble(int slot)
    {
        var v = new XInputVibration();
        XInputSetState((uint)slot, ref v);
    }

    private static void Log(string line) => OpenMega.Hardware.RemixLink.Log("Game controllers: " + line);

    /// <summary>Plugs in <paramref name="count"/> virtual controllers (one per Remix player) and waits for Windows to number them.</summary>
    public IReadOnlyList<int> Connect(int count)
    {
        lock (_gate)
        {
            DisconnectCore();
            var slots = new List<int>();
            for (var i = 0; i < count; i++)
            {
                var pad = _client.CreateXbox360Controller();
                pad.AutoSubmitReport = false;
                var k = i;
                pad.FeedbackReceived += (_, e) => OnFeedback(k, e);
                pad.Connect();
                _pads.Add(pad);
                slots.Add(FindSlot(pad, i, slots));
            }
            Slots = slots;
            return slots;
        }
    }

    /// <summary>
    /// Which XInput slot the new controller really got. ViGEmBus's own answer (UserIndex) can be wrong when
    /// a Bluetooth Xbox controller is connected (it said 0; the presses came in on 1), so this looks: it puts
    /// a tiny, unique value on the left stick (far inside every dead zone), finds the slot showing it, and
    /// clears it again. Done before the game starts.
    /// </summary>
    private static int FindSlot(IXbox360Controller pad, int nth, List<int> taken)
    {
        var marker = (short)(1201 + nth * 37);
        pad.SetAxisValue(Xbox360Axis.LeftThumbX, marker);
        pad.SetAxisValue(Xbox360Axis.LeftThumbY, (short)-marker);
        try
        {
            for (var tries = 0; tries < 75; tries++) // up to ~1.5 s: Windows numbers a new controller a moment after it's plugged in
            {
                pad.SubmitReport();
                for (uint slot = 0; slot < 4; slot++)
                    if (!taken.Contains((int)slot) && XInputGetState(slot, out var s) == 0
                        && s.ThumbLX == marker && s.ThumbLY == -marker)
                        return (int)slot;
                Thread.Sleep(20);
            }
            // Not seen: fall back on what the driver says.
            try { return pad.UserIndex; }
            catch (Exception e) when (e is Xbox360UserIndexNotReportedException or InvalidOperationException) { return -1; }
        }
        finally
        {
            pad.SetAxisValue(Xbox360Axis.LeftThumbX, 0);
            pad.SetAxisValue(Xbox360Axis.LeftThumbY, 0);
            pad.SubmitReport();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short ThumbLX, ThumbLY, ThumbRX, ThumbRY;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint userIndex, out XInputState state);

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputVibration { public ushort Left, Right; }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputSetState(uint userIndex, ref XInputVibration vibration);

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint ms);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint ms);

    /// <summary>
    /// The state of <paramref name="player"/>'s controller, as RetroPad buttons (RetroArchRemote ids) and
    /// axes (left X, left Y, right X, right Y; Y down = positive), laid out on an Xbox 360 controller the
    /// way RetroArch maps one: RetroPad B = Xbox A (bottom), Y = X (left), A = B (right), X = Y (top).
    /// </summary>
    public void Set(int player, ushort retroPad, ReadOnlySpan<short> axes)
    {
        lock (_gate)
        {
            if (player < 0 || player >= _pads.Count) return;
            var pad = _pads[player];
            bool On(int id) => (retroPad & (1 << id)) != 0;
            pad.SetButtonState(Xbox360Button.A, On(RetroArchRemote.B));
            pad.SetButtonState(Xbox360Button.X, On(RetroArchRemote.Y));
            pad.SetButtonState(Xbox360Button.B, On(RetroArchRemote.A));
            pad.SetButtonState(Xbox360Button.Y, On(RetroArchRemote.X));
            pad.SetButtonState(Xbox360Button.Back, On(RetroArchRemote.Select));
            pad.SetButtonState(Xbox360Button.Start, On(RetroArchRemote.Start));
            pad.SetButtonState(Xbox360Button.Up, On(RetroArchRemote.Up));
            pad.SetButtonState(Xbox360Button.Down, On(RetroArchRemote.Down));
            pad.SetButtonState(Xbox360Button.Left, On(RetroArchRemote.Left));
            pad.SetButtonState(Xbox360Button.Right, On(RetroArchRemote.Right));
            pad.SetButtonState(Xbox360Button.LeftShoulder, On(RetroArchRemote.L));
            pad.SetButtonState(Xbox360Button.RightShoulder, On(RetroArchRemote.R));
            pad.SetButtonState(Xbox360Button.LeftThumb, On(RetroArchRemote.L3));
            pad.SetButtonState(Xbox360Button.RightThumb, On(RetroArchRemote.R3));
            pad.SetSliderValue(Xbox360Slider.LeftTrigger, On(RetroArchRemote.L2) ? byte.MaxValue : (byte)0);
            pad.SetSliderValue(Xbox360Slider.RightTrigger, On(RetroArchRemote.R2) ? byte.MaxValue : (byte)0);
            static short Up(short down) => (short)Math.Clamp(-down, -32767, 32767); // Xbox sticks: up = positive
            pad.SetAxisValue(Xbox360Axis.LeftThumbX, axes.Length > 0 ? axes[0] : (short)0);
            pad.SetAxisValue(Xbox360Axis.LeftThumbY, axes.Length > 1 ? Up(axes[1]) : (short)0);
            pad.SetAxisValue(Xbox360Axis.RightThumbX, axes.Length > 2 ? axes[2] : (short)0);
            pad.SetAxisValue(Xbox360Axis.RightThumbY, axes.Length > 3 ? Up(axes[3]) : (short)0);
            pad.SubmitReport();
        }
    }

    /// <summary>Lets go of everything on every virtual controller.</summary>
    public void ReleaseAll()
    {
        int count;
        lock (_gate) count = _pads.Count;
        for (var p = 0; p < count; p++) Set(p, 0, [0, 0, 0, 0]);
        lock (_gate) Array.Fill(_dirty, true); // PC controllers copied in: sent again on the next pass
    }

    /// <summary>Unplugs the virtual controllers (the game ended).</summary>
    public void Disconnect()
    {
        StopRouting(); // first: the pass-through takes the same lock
        lock (_gate)
        {
            foreach (var slot in _owner) if (slot >= 0) StopRumble(slot);
            Array.Fill(_owner, -1);
            DisconnectCore();
        }
    }

    private void DisconnectCore()
    {
        foreach (var pad in _pads)
            try { pad.Disconnect(); } catch (Exception e) when (e is VigemTargetNotPluggedInException or InvalidOperationException) { }
        _pads.Clear();
        Slots = [];
    }

    public void Dispose()
    {
        Disconnect();
        _client.Dispose();
    }
}
