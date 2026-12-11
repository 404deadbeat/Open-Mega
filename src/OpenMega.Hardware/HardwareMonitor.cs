using OpenMega.Core.Hardware;

namespace OpenMega.Hardware;

/// <summary>Polls every hardware extension in the background and reports changes.</summary>
public sealed class HardwareMonitor : IDisposable
{
    private readonly IReadOnlyList<IHardwareExtension> _extensions;
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<string, HardwareSnapshot> _latest = new();
    private readonly Lock _gate = new();

    public HardwareMonitor(IEnumerable<IHardwareExtension> extensions, TimeSpan interval)
    {
        _extensions = extensions.ToList();
        _ = Task.Run(() => LoopAsync(interval, _cts.Token));
    }

    /// <summary>Raised on a background thread whenever a scan completes.</summary>
    public event Action<IReadOnlyList<HardwareSnapshot>>? Updated;

    public IReadOnlyList<HardwareSnapshot> Latest
    {
        get { lock (_gate) return _latest.Values.ToList(); }
    }

    public void ScanNow() => _ = Task.Run(ScanAll);

    private async Task LoopAsync(TimeSpan interval, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            ScanAll();
            try { await Task.Delay(interval, ct); } catch (OperationCanceledException) { }
        }
    }

    private void ScanAll()
    {
        var results = new List<HardwareSnapshot>();
        foreach (var ext in _extensions)
        {
            HardwareSnapshot snap;
            try { snap = ext.Scan(); }
            catch (Exception ex)
            {
                snap = new HardwareSnapshot(ext.Id, ext.DisplayName, false, "Detection error: " + ex.Message, [], null, DateTime.Now);
            }
            results.Add(snap);
        }
        lock (_gate) foreach (var r in results) _latest[r.ExtensionId] = r;
        Updated?.Invoke(results);
    }

    public void Dispose() => _cts.Cancel();
}
