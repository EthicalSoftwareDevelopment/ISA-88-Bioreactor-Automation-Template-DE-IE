using System.Threading.Channels;
using Bioreactor.Core;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace BioreactorOpcUaClient;

/// <summary>Publishes live tag values + alarms to Redis (shared state; FR-HA-04).</summary>
public sealed class RedisLiveStateStore : ILiveStateStore, IAsyncDisposable
{
    private readonly RedisOptions _opts;
    private readonly ILogger<RedisLiveStateStore> _log;
    private readonly Channel<Action<IDatabase>> _ops = Channel.CreateBounded<Action<IDatabase>>(
        new BoundedChannelOptions(20_000) { FullMode = BoundedChannelFullMode.DropOldest });
    private ConnectionMultiplexer? _mux;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private bool _down;

    public RedisLiveStateStore(RedisOptions opts, ILogger<RedisLiveStateStore> log)
    {
        _opts = opts;
        _log = log;
    }

    public void Start()
    {
        if (!_opts.Enabled) { _log.LogInformation("Redis disabled; live state not published."); return; }
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    public void Publish(LiveTag tag)
    {
        if (!_opts.Enabled) return;
        var payload = $"{tag.Value}|{tag.Quality}|{tag.TimestampUtc:O}";
        _ops.Writer.TryWrite(db => db.HashSet(RedisKeys.LiveHash, tag.Name, payload));
        _ops.Writer.TryWrite(db => db.StringSet(RedisKeys.LiveTimestamp, DateTime.UtcNow.ToString("O")));
    }

    public void PublishAlarm(AlarmState a)
    {
        if (!_opts.Enabled) return;
        _ops.Writer.TryWrite(db => db.HashSet(RedisKeys.AlarmsHash, new HashEntry[]
        {
            new("Code", a.Code), new("Message", a.Message),
            new("Active", a.Active ? 1 : 0), new("Latched", a.Latched ? 1 : 0)
        }));
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (_mux is null)
            {
                try
                {
                    _mux = await ConnectionMultiplexer.ConnectAsync(_opts.ConnectionString).ConfigureAwait(false);
                    _log.LogInformation("Live state -> Redis {Conn}", _opts.ConnectionString);
                }
                catch (Exception ex)
                {
                    if (!_down) { _log.LogWarning(ex, "Redis connect failed; retrying."); _down = true; }
                    try { await Task.Delay(2000, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
                    continue;
                }
            }

            var db = _mux.GetDatabase();
            while (_ops.Reader.TryRead(out var op))
            {
                try { op(db); if (_down) { _log.LogInformation("Redis live state recovered."); _down = false; } }
                catch (Exception ex) { if (!_down) { _log.LogWarning(ex, "Redis publish failed."); _down = true; } break; }
            }

            try { await Task.Delay(250, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        if (_loop is not null) { try { await _loop.ConfigureAwait(false); } catch { } }
        if (_mux is not null) await _mux.DisposeAsync().ConfigureAwait(false);
    }
}
