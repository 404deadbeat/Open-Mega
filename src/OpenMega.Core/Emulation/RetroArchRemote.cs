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
/// poll). Anything sent faster waits in the socket's queue and every later press waits behind it, so this
/// sends at most one message per player per frame: button changes first, then stick movement (latest value
/// only), then, when there's nothing else, one refresh message now and then in case a message was lost.
/// </summary>
public sealed class RetroArchRemote : IDisposable
{
    public const int BasePort = 55400;
    // RetroPad button ids (libretro.h).
    public const int B = 0, Y = 1, Select = 2, Start = 3, Up = 4, Down = 5, Left = 6, Right = 7,
        A = 8, X = 9, L = 10, R = 11, L2 = 12, R2 = 13, L3 = 14, R3 = 15;

    /// <summary>A little over one 60 Hz frame, so RetroArch always finishes a message before the next arrives.</summary>
    public const long MinGapMs = 17;
    /// <summary>When nothing has changed, one refresh message this often (a full round takes 20 of them).</summary>
    public const long RefreshMs = 250;

    private readonly UdpClient _udp = new();
    private readonly IPEndPoint[] _targets;
    private readonly Lock _gate = new();
    private readonly Player[] _players;
    private readonly Timer? _pump;
    private readonly Func<long> _now;
    private readonly Action<int, int, int, int, ushort> _send;

    private sealed class Player
    {
        public ushort Buttons, SentButtons;
        public readonly short[] Axes = new short[4], SentAxes = new short[4];
        public long LastSend = long.MinValue / 2, LastRefresh;
        public int NextRefresh;
    }

    public RetroArchRemote(int players = 4) : this(players, null, null) { }

    /// <summary>For tests: a clock and a sender in place of the real ones (no timer then: call <see cref="Pump"/>).</summary>
    internal RetroArchRemote(int players, Func<long>? now, Action<int, int, int, int, ushort>? send)
    {
        _targets = Enumerable.Range(0, players).Select(p => new IPEndPoint(IPAddress.Loopback, BasePort + p)).ToArray();
        _players = Enumerable.Range(0, players).Select(_ => new Player()).ToArray();
        _now = now ?? (() => Environment.TickCount64);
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
        // 3. Now and then, one message repeating the current state (16 buttons, then 4 axes, round and round).
        if (now - p.LastRefresh < RefreshMs) return;
        p.LastRefresh = now;
        var k = p.NextRefresh;
        p.NextRefresh = (k + 1) % 20;
        if (k < 16) Emit(player, p, now, 1, 0, k, (ushort)((p.SentButtons >> k) & 1));
        else Emit(player, p, now, 5, (k - 16) / 2, (k - 16) % 2, unchecked((ushort)p.SentAxes[k - 16]));
    }

    private void Emit(int player, Player p, long now, int device, int index, int id, ushort state)
    {
        p.LastSend = now;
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
