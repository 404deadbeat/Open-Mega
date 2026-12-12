using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using Nefarius.ViGEm.Client.Targets.Xbox360.Exceptions;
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
                pad.Connect();
                _pads.Add(pad);
                slots.Add(WaitForSlot(pad));
            }
            Slots = slots;
            return slots;
        }
    }

    private static int WaitForSlot(IXbox360Controller pad)
    {
        // Windows gives the new controller its XInput number a moment after it's plugged in.
        for (var tries = 0; tries < 50; tries++)
        {
            try { return pad.UserIndex; }
            catch (Exception e) when (e is Xbox360UserIndexNotReportedException or InvalidOperationException) { Thread.Sleep(20); }
        }
        return -1;
    }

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
    }

    /// <summary>Unplugs the virtual controllers (the game ended).</summary>
    public void Disconnect()
    {
        lock (_gate) DisconnectCore();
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
