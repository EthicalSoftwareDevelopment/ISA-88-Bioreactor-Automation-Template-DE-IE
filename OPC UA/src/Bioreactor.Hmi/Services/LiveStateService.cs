using Bioreactor.Core;
using StackExchange.Redis;

namespace Bioreactor.Hmi.Services;

/// <summary>A live tag value read from Redis shared state.</summary>
public sealed record LiveValue(string Name, string Value, string Quality, DateTime TimestampUtc);

/// <summary>Reads live tag values + alarm summary from Redis (stateless HMI). FR-HMI-01/03.</summary>
public sealed class LiveStateService(IConnectionMultiplexer redis)
{
    public async Task<IReadOnlyList<LiveValue>> GetTagsAsync()
    {
        var entries = await redis.GetDatabase().HashGetAllAsync(RedisKeys.LiveHash);
        var list = new List<LiveValue>(entries.Length);
        foreach (var e in entries)
        {
            var parts = e.Value.ToString().Split('|');
            var ts = parts.Length > 2 && DateTime.TryParse(parts[2], null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t : DateTime.MinValue;
            list.Add(new LiveValue(e.Name.ToString(), parts.Length > 0 ? parts[0] : string.Empty, parts.Length > 1 ? parts[1] : string.Empty, ts));
        }
        return list;
    }

    public async Task<AlarmState> GetAlarmAsync()
    {
        var entries = await redis.GetDatabase().HashGetAllAsync(RedisKeys.AlarmsHash);
        var map = entries.ToDictionary(e => e.Name.ToString(), e => e.Value.ToString());
        var code = map.TryGetValue("Code", out var c) && int.TryParse(c, out var ci) ? ci : 0;
        return new AlarmState(
            code,
            map.GetValueOrDefault("Message", string.Empty),
            map.GetValueOrDefault("Active", "0") == "1",
            map.GetValueOrDefault("Latched", "0") == "1");
    }

    public async Task<DateTime?> GetLastUpdateAsync()
    {
        var v = await redis.GetDatabase().StringGetAsync(RedisKeys.LiveTimestamp);
        return v.HasValue && DateTime.TryParse(v!, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t : null;
    }
}
