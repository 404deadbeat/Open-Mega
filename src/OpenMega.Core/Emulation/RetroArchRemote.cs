using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace OpenMega.Core.Emulation;

/// <summary>
/// Feeds a controller into RetroArch through its "network remote" input (UDP, port 55400 + player).
/// Each message is RetroArch's struct remote_message { int port; int device; int index; int id; uint16 state; }
/// = 20 bytes with padding, little-endian. Device 1 = joypad button, 5 = analog axis.
/// </summary>
public sealed class RetroArchRemote : IDisposable
{
    public const int BasePort = 55400;

    // RetroPad button ids (libretro.h).
    public const int B = 0, Y = 1, Select = 2, Start = 3, Up = 4, Down = 5, Left = 6, Right = 7,
        A = 8, X = 9, L = 10, R = 11, L2 = 12, R2 = 13, L3 = 14, R3 = 15;

    private readonly UdpClient _udp = new();
    private readonly IPEndPoint[] _targets;
    private readonly ushort[] _buttons;
    private readonly short[,] _axes;
    private long _lastFull;

    public RetroArchRemote(int players = 4)
    {
        _targets = Enumerable.Range(0, players).Select(p => new IPEndPoint(IPAddress.Loopback, BasePort + p)).ToArray();
        _buttons = new ushort[players];
        _axes = new short[players, 4];
    }

    /// <summary>
    /// Sends what changed for <paramref name="player"/> (0-based). Everything is re-sent twice a
    /// second so a lost packet can't leave a button stuck.
    /// </summary>
    /// <param name="axes">Left X, left Y, right X, right Y, -32767..32767 (Y down = positive).</param>
    public void Update(int player, ushort buttons, ReadOnlySpan<short> axes)
    {
        if (player < 0 || player >= _targets.Length) return;
        var full = Environment.TickCount64 - _lastFull > 500;
        if (full) _lastFull = Environment.TickCount64;

        var changed = (ushort)(buttons ^ _buttons[player]);
        for (var id = 0; id < 16; id++)
            if (full || (changed & (1 << id)) != 0)
                Send(player, 1, 0, id, (ushort)((buttons >> id) & 1));
        _buttons[player] = buttons;

        for (var a = 0; a < 4 && a < axes.Length; a++)
        {
            if (!full && axes[a] == _axes[player, a]) continue;
            _axes[player, a] = axes[a];
            Send(player, 5, a / 2, a % 2, unchecked((ushort)axes[a]));
        }
    }

    /// <summary>Releases everything for a player (controller unplugged).</summary>
    public void Clear(int player) => Update(player, 0, [0, 0, 0, 0]);

    private void Send(int player, int device, int index, int id, ushort state)
    {
        Span<byte> msg = stackalloc byte[20];
        BinaryPrimitives.WriteInt32LittleEndian(msg, player);
        BinaryPrimitives.WriteInt32LittleEndian(msg[4..], device);
        BinaryPrimitives.WriteInt32LittleEndian(msg[8..], index);
        BinaryPrimitives.WriteInt32LittleEndian(msg[12..], id);
        BinaryPrimitives.WriteUInt16LittleEndian(msg[16..], state);
        try { _udp.Send(msg, _targets[player]); } catch (SocketException) { }
    }

    public void Dispose() => _udp.Dispose();
}
