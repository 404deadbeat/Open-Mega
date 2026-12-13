using System.Collections.Concurrent;

namespace OpenMega.Libretro;

/// <summary>
/// The one thread every game runs on, kept for as long as O-Mega runs. Cores expect a big stack, as RetroArch
/// gives them. And it never ends while O-Mega runs, because some cores stay in memory after they are unloaded
/// (Dolphin), and a thread ending then gets stuck in their clean-up.
/// </summary>
public static class GameThread
{
    private static readonly BlockingCollection<Action> Work = new();
    private static Thread? _thread;
    private static readonly Lock Gate = new();

    /// <summary>Runs <paramref name="work"/> on the game thread (after any game before it has ended).</summary>
    public static void Run(Action work)
    {
        lock (Gate)
        {
            if (_thread is null)
            {
                _thread = new Thread(Loop, 64 * 1024 * 1024) { IsBackground = true, Name = "O-Mega game" };
                _thread.Start();
            }
        }
        Work.Add(work);
    }

    private static void Loop()
    {
        foreach (var work in Work.GetConsumingEnumerable())
            try { work(); } catch { /* each game reports its own errors */ }
    }
}
