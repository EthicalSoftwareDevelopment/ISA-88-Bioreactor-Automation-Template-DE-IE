using Bioreactor.Core;
using Microsoft.Extensions.Logging;

namespace BioreactorOpcUaClient;

/// <summary>
/// Store-and-forward decorator (FR-HIST-04). Routes samples to the primary historian
/// while it is healthy; otherwise buffers them (bounded) and flushes on recovery.
/// </summary>
public sealed class BufferedHistorian : IHistorian
{
    private readonly IHistorian _primary;
    private readonly HistorianOptions _opts;
    private readonly ILogger<BufferedHistorian> _log;
    private readonly object _gate = new();
    private readonly Queue<TagSample> _samples = new();
    private readonly Queue<AlarmRecord> _alarms = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private long _dropped;

    public BufferedHistorian(IHistorian primary, HistorianOptions opts, ILogger<BufferedHistorian> log)
    {
        _primary = primary;
        _opts = opts;
        _log = log;
    }

    public string Name => $"Buffered({_primary.Name})";

    public bool IsHealthy => _primary.IsHealthy;

    public void Start()
    {
        _primary.Start();
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    public void Enqueue(TagSample sample)
    {
        if (_primary.IsHealthy) { _primary.Enqueue(sample); return; }
        lock (_gate)
        {
            if (_samples.Count >= _opts.BufferCapacity) { _samples.Dequeue(); _dropped++; }
            _samples.Enqueue(sample);
        }
    }

    public void EnqueueAlarm(AlarmRecord record)
    {
        if (_primary.IsHealthy) { _primary.EnqueueAlarm(record); return; }
        lock (_gate)
        {
            if (_alarms.Count < _opts.BufferCapacity) _alarms.Enqueue(record);
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(1000, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }

            if (!_primary.IsHealthy) continue;

            List<TagSample>? samples = null;
            List<AlarmRecord>? alarms = null;
            lock (_gate)
            {
                if (_samples.Count > 0) { samples = new List<TagSample>(_samples); _samples.Clear(); }
                if (_alarms.Count > 0) { alarms = new List<AlarmRecord>(_alarms); _alarms.Clear(); }
            }

            if (samples is not null)
            {
                foreach (var s in samples) _primary.Enqueue(s);
                _log.LogInformation("Store-and-forward: flushed {Count} buffered sample(s) to {Store}.", samples.Count, _primary.Name);
            }
            if (alarms is not null)
            {
                foreach (var a in alarms) _primary.EnqueueAlarm(a);
            }

            var dropped = Interlocked.Exchange(ref _dropped, 0);
            if (dropped > 0) _log.LogWarning("Store-and-forward buffer overflow: dropped {Dropped} sample(s).", dropped);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        if (_loop is not null) { try { await _loop.ConfigureAwait(false); } catch { } }
        _cts?.Dispose();
        await _primary.DisposeAsync().ConfigureAwait(false);
    }
}
