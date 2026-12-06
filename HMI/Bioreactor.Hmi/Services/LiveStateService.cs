using Bioreactor.Core;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Bioreactor.Hmi.Services;

/// <summary>A live tag value read from Redis shared state.</summary>
public sealed record LiveValue(string Name, string Value, string Quality, DateTime TimestampUtc);

/// <summary>
/// Shared, cached view of the live state (Redis). One background refresh (1 Hz)
/// serves all circuits/replicas — avoids per-circuit Redis polling (M8). FR-HMI-01/03.
/// </summary>
public sealed class LiveStateService : IAsyncDisposable
{
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<LiveStateService> _log;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private Snapshot _snapshot = Snapshot.Empty;

    public LiveStateService(IConnectionMultiplexer redis, ILogger<LiveStateService> log)
    {
        _redis = redis;
        _log = log;
        _loop = Task.Run(() => RefreshLoopAsync(_cts.Token));
    }

    public IReadOnlyList<LiveValue> Tags => _snapshot.Tags;

    public AlarmState? Alarm => _snapshot.Alarm;

    public DateTime? LastUpdate => _snapshot.LastUpdate;

    /// <summary>Id of the active collector (Redis leader key), or null when no leader is present.</summary>
    public string? LeaderId => _snapshot.LeaderId;

    /// <summary>False when the last Redis refresh failed.</summary>
    public bool RedisOk => _snapshot.RedisOk;

    private async Task RefreshLoopAsync(CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(ct)) await RefreshAsync();
        }
        catch (OperationCanceledException) { }
    }

    private async Task RefreshAsync()
    {
        try
        {
            var db = _redis.GetDatabase();

            var hash = await db.HashGetAllAsync(RedisKeys.LiveHash);
            var tags = new List<LiveValue>(hash.Length);
            foreach (var e in hash)
            {
                LiveTag? t = null;
                try { t = System.Text.Json.JsonSerializer.Deserialize<LiveTag>(e.Value.ToString()); } catch { /* legacy payload */ }
                tags.Add(t is not null
                    ? new LiveValue(t.Value.Name, t.Value.Value, t.Value.Quality, t.Value.TimestampUtc)
                    : new LiveValue(e.Name.ToString(), e.Value.ToString(), string.Empty, DateTime.MinValue));
            }

            var alarmEntries = await db.HashGetAllAsync(RedisKeys.AlarmsHash);
            AlarmState? alarm = null;
            if (alarmEntries.Length > 0)
            {
                var map = alarmEntries.ToDictionary(x => x.Name.ToString(), x => x.Value.ToString());
                alarm = new AlarmState(
                    map.TryGetValue("Code", out var c) && int.TryParse(c, out var ci) ? ci : 0,
                    map.GetValueOrDefault("Message", string.Empty),
                    map.GetValueOrDefault("Active", "0") == "1",
                    map.GetValueOrDefault("Latched", "0") == "1");
            }

            var ts = await db.StringGetAsync(RedisKeys.LiveTimestamp);
            DateTime? last = ts.HasValue && DateTime.TryParse(ts!, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t2) ? t2 : null;

            var leader = await db.StringGetAsync(RedisKeys.LeaderKey);

            _snapshot = new Snapshot(tags, alarm, last, leader.HasValue ? leader.ToString() : null, true);
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Live state refresh failed (Redis unavailable?).");
            _snapshot = _snapshot with { RedisOk = false };
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { await _loop.ConfigureAwait(false); } catch { /* ignore */ }
        _cts.Dispose();
    }

    private sealed record Snapshot(IReadOnlyList<LiveValue> Tags, AlarmState? Alarm, DateTime? LastUpdate, string? LeaderId, bool RedisOk)
    {
        public static readonly Snapshot Empty = new(Array.Empty<LiveValue>(), null, null, null, false);
    }
}

