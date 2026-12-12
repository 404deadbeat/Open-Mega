using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OpenMega.Core.Emulation;

/// <summary>
/// RetroArch's network commands (UDP, plain text, port 55355), enabled in the settings copy
/// OpenMega starts RetroArch with. Used by the in-game menu: pause, save/load state, filters…
/// </summary>
public sealed class RetroArchCommands(int port = RetroArchCommands.DefaultPort) : IDisposable
{
    public const int DefaultPort = 55355;
    private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly IPEndPoint _target = new(IPAddress.Loopback, port);
    private readonly Lock _gate = new();

    public void Send(string command)
    {
        var bytes = Encoding.ASCII.GetBytes(command);
        lock (_gate)
        {
            try { _udp.Send(bytes, bytes.Length, _target); } catch (SocketException) { }
        }
    }

    /// <summary>Sends a command that answers (e.g. GET_STATUS) and returns the reply, or null.</summary>
    public string? Ask(string command, int timeoutMs = 400)
    {
        lock (_gate)
        {
            try
            {
                while (_udp.Available > 0) { IPEndPoint? any = null; _udp.Receive(ref any); }
                var bytes = Encoding.ASCII.GetBytes(command);
                _udp.Send(bytes, bytes.Length, _target);
                _udp.Client.ReceiveTimeout = timeoutMs;
                IPEndPoint? from = null;
                return Encoding.ASCII.GetString(_udp.Receive(ref from)).Trim();
            }
            catch (SocketException) { return null; }
        }
    }

    /// <summary>"PLAYING", "PAUSED", "CONTENTLESS" or null when RetroArch doesn't answer.</summary>
    public string? Status() => Ask("GET_STATUS") is { } r && r.StartsWith("GET_STATUS ")
        ? r["GET_STATUS ".Length..].Split(' ', ',')[0]
        : null;

    /// <summary>Waits until a game is running (or paused). False on timeout.</summary>
    public bool WaitUntilRunning(int timeoutMs)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until)
        {
            if (Status() is "PLAYING" or "PAUSED") return true;
            Thread.Sleep(150);
        }
        return false;
    }

    private readonly object _pauseLock = new();

    public void Pause()
    {
        lock (_pauseLock)
            if (Status() == "PLAYING") Send("PAUSE_TOGGLE");
    }

    /// <summary>
    /// Un-pauses, and keeps checking until the game really runs: right after a state loads,
    /// RetroArch can be too busy to answer, and a missed answer used to leave the game frozen.
    /// </summary>
    public void Resume()
    {
        lock (_pauseLock)
        {
            var until = Environment.TickCount64 + 4000;
            while (Environment.TickCount64 < until)
            {
                switch (Status())
                {
                    case "PLAYING": return;
                    case "PAUSED": Send("PAUSE_TOGGLE"); Thread.Sleep(200); break;
                    default: Thread.Sleep(150); break; // busy (loading a state): ask again
                }
            }
        }
    }

    public void Dispose() => _udp.Dispose();
}
