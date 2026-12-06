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
    private readonly Channel<LiveTag> _tags = Channel.CreateBounded<LiveTag>(
        new BoundedChannelOptions(20_000) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Channel<AlarmState> _alarms = Channel.CreateBounded<AlarmState>(
        new BoundedChannelOptions(1_000) { FullMode = BoundedChannelFullMode.DropOldest });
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
        _tags.Writer.TryWrite(tag);
    }

    public void PublishAlarm(AlarmState a)
    {
        if (!_opts.Enabled) return;
        _alarms.Writer.TryWrite(a);
    }

    private static string Json(LiveTag t) => System.Text.Json.JsonSerializer.Serialize(t);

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

            // Coalesce all pending tags into ONE HSET + ONE timestamp SET per cycle (M1).
            var entries = new Dictionary<string, HashEntry>();
            while (_tags.Reader.TryRead(out var tag)) entries[tag.Name] = new HashEntry(tag.Name, Json(tag));
            var alarms = new List<AlarmState>();
            while (_alarms.Reader.TryRead(out var a)) alarms.Add(a);

            try
            {
                if (entries.Count > 0)
                {
                    await db.HashSetAsync(RedisKeys.LiveHash, entries.Values.ToArray()).ConfigureAwait(false);
                    await db.StringSetAsync(RedisKeys.LiveTimestamp, DateTime.UtcNow.ToString("O")).ConfigureAwait(false);
                }
                foreach (var a in alarms)
                {
                    await db.HashSetAsync(RedisKeys.AlarmsHash, new HashEntry[]
                    {
                        new("Code", a.Code), new("Message", a.Message),
                        new("Active", a.Active ? 1 : 0), new("Latched", a.Latched ? 1 : 0)
                    }).ConfigureAwait(false);
                }
                if (_down) { _log.LogInformation("Redis live state recovered."); _down = false; }
            }
            catch (Exception ex)
            {
                if (!_down) { _log.LogWarning(ex, "Redis publish failed."); _down = true; }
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
