using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("OpenMega.Tests")]

namespace OpenMega.Core.Emulation;

/// <summary>
/// Feeds a controller into RetroArch through its "network remote" input (UDP, port 55400 + player).
/// Each message is RetroArch's struct remote_message { int port; int device; int index; int id; uint16 state; }
/// = 20 bytes with padding, little-endian. Device 1 = joypad button, 5 = analog axis.
///
/// RetroArch takes ONE message per player each frame (input_driver.c: a single recvfrom per user per
/// poll). Anything sent faster waits in the socket's queue and every later press waits behind it. And on
/// Windows a frame with no message RESETS all of that player's buttons (it checks errno, which Winsock
/// doesn't set). So while anything is held this sends one message every frame, no more: button changes
/// first, then stick movement (latest value only), then the held buttons and sticks again, in turn.
/// With nothing held, just one refresh message now and then.
/// </summary>
public sealed class RetroArchRemote : IDisposable
{
    public const int BasePort = 55400;
    // RetroPad button ids (libretro.h).
    public const int B = 0, Y = 1, Select = 2, Start = 3, Up = 4, Down = 5, Left = 6, Right = 7,
        A = 8, X = 9, L = 10, R = 11, L2 = 12, R2 = 13, L3 = 14, R3 = 15;

    /// <summary>
    /// One 60 Hz frame. A hair longer than RetroArch's frame (60.1 Hz for SNES) so no queue builds up; the
    /// rare frame it then misses is put right by the next message.
    /// </summary>
    public const double MinGapMs = 16.7;
    /// <summary>When nothing has changed, one refresh message this often (a full round takes 20 of them).</summary>
    public const double RefreshMs = 250;

    /// <summary>
    /// Readings come every few ms while a pad is there. None for this long (a pad unplugged, the module
    /// gone quiet) and everything is let go, rather than repeating the last reading forever.
    /// </summary>
    public const double StaleMs = 150;

    private readonly UdpClient _udp = new();
    private readonly IPEndPoint[] _targets;
    private readonly Lock _gate = new();
    private readonly Player[] _players;
    private readonly Timer? _pump;
    private readonly Func<double> _now;
    private readonly Action<int, int, int, int, ushort> _send;

    private sealed class Player
    {
        public ushort Buttons, SentButtons;
        public readonly short[] Axes = new short[4], SentAxes = new short[4];
        public double LastSend = double.MinValue, LastRefresh, LastUpdate;
        public int NextRefresh, NextHeld;
    }

    public RetroArchRemote(int players = 4) : this(players, null, null) { }

    /// <summary>For tests: a clock and a sender in place of the real ones (no timer then: call <see cref="Pump"/>).</summary>
    internal RetroArchRemote(int players, Func<double>? now, Action<int, int, int, int, ushort>? send)
    {
        _targets = Enumerable.Range(0, players).Select(p => new IPEndPoint(IPAddress.Loopback, BasePort + p)).ToArray();
        _players = Enumerable.Range(0, players).Select(_ => new Player()).ToArray();
        // Stopwatch, not TickCount64: that one only moves every ~15.6 ms on Windows.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _now = now ?? (() => clock.Elapsed.TotalMilliseconds);
        _send = send ?? SendUdp;
        // Sends what's still waiting when no new readings come in (a pad unplugged, the game menu opened).
        if (now is null) _pump = new Timer(_ => Pump(), null, 5, 5);
    }

    /// <summary>The controller's state for <paramref name="player"/> (0-based); sent as soon as RetroArch can take it.</summary>
    /// <param name="axes">Left X, left Y, right X, right Y, -32767..32767 (Y down = positive).</param>
    public void Update(int player, ushort buttons, ReadOnlySpan<short> axes)
    {
        if (player < 0 || player >= _players.Length) return;
        lock (_gate)
        {
            var p = _players[player];
            p.LastUpdate = _now();
            p.Buttons = buttons;
            for (var a = 0; a < 4 && a < axes.Length; a++) p.Axes[a] = axes[a];
            PumpOne(player);
        }
    }

    /// <summary>Releases everything for a player (controller unplugged).</summary>
    public void Clear(int player) => Update(player, 0, [0, 0, 0, 0]);

    /// <summary>Sends the next waiting message for every player whose frame gap has passed.</summary>
    internal void Pump()
    {
        lock (_gate)
            for (var i = 0; i < _players.Length; i++) PumpOne(i);
    }

    private void PumpOne(int player)
    {
        var p = _players[player];
        var now = _now();
        if (now - p.LastUpdate > StaleMs && (p.Buttons != 0 || p.Axes.Any(a => a != 0)))
        {
            p.Buttons = 0;
            Array.Clear(p.Axes);
        }
        if (now - p.LastSend < MinGapMs) return;

        // 1. A button that changed (the lowest id first).
        var changed = (ushort)(p.Buttons ^ p.SentButtons);
        if (changed != 0)
        {
            var id = System.Numerics.BitOperations.TrailingZeroCount(changed);
            var on = (ushort)((p.Buttons >> id) & 1);
            p.SentButtons = (ushort)((p.SentButtons & ~(1 << id)) | (on << id));
            Emit(player, p, now, 1, 0, id, on);
            return;
        }
        // 2. A stick that moved: its latest position.
        for (var a = 0; a < 4; a++)
        {
            if (p.Axes[a] == p.SentAxes[a]) continue;
            p.SentAxes[a] = p.Axes[a];
            Emit(player, p, now, 5, a / 2, a % 2, unchecked((ushort)p.Axes[a]));
            return;
        }
        // 3. Something held: again, every frame, or RetroArch lets go of it (held buttons and sticks in turn).
        var held = new List<int>(20);
        for (var id = 0; id < 16; id++) if ((p.SentButtons & (1 << id)) != 0) held.Add(id);
        for (var a = 0; a < 4; a++) if (p.SentAxes[a] != 0) held.Add(16 + a);
        if (held.Count > 0)
        {
            var k = held[p.NextHeld++ % held.Count];
            if (k < 16) Emit(player, p, now, 1, 0, k, 1);
            else Emit(player, p, now, 5, (k - 16) / 2, (k - 16) % 2, unchecked((ushort)p.SentAxes[k - 16]));
            return;
        }
        // 4. Nothing held: now and then, one message repeating the current state (16 buttons, then 4 axes, round and round).
        if (now - p.LastRefresh < RefreshMs) return;
        p.LastRefresh = now;
        var r = p.NextRefresh;
        p.NextRefresh = (r + 1) % 20;
        if (r < 16) Emit(player, p, now, 1, 0, r, (ushort)((p.SentButtons >> r) & 1));
        else Emit(player, p, now, 5, (r - 16) / 2, (r - 16) % 2, unchecked((ushort)p.SentAxes[r - 16]));
    }

    private void Emit(int player, Player p, double now, int device, int index, int id, ushort state)
    {
        // Keep a steady beat: the next message is due one gap after this one was due, not after it went out
        // (readings come every ~3 ms, so "16.7 ms since the last" would really mean every 18 ms, and RetroArch
        // would miss messages). After a pause, start again from now.
        p.LastSend = now - p.LastSend < MinGapMs * 2 ? p.LastSend + MinGapMs : now;
        _send(player, device, index, id, state);
    }

    private void SendUdp(int player, int device, int index, int id, ushort state)
    {
        Span<byte> msg = stackalloc byte[20];
        BinaryPrimitives.WriteInt32LittleEndian(msg, player);
        BinaryPrimitives.WriteInt32LittleEndian(msg[4..], device);
        BinaryPrimitives.WriteInt32LittleEndian(msg[8..], index);
        BinaryPrimitives.WriteInt32LittleEndian(msg[12..], id);
        BinaryPrimitives.WriteUInt16LittleEndian(msg[16..], state);
        try { _udp.Send(msg, _targets[player]); } catch (SocketException) { }
    }

    public void Dispose()
    {
        _pump?.Dispose();
        _udp.Dispose();
    }
}
