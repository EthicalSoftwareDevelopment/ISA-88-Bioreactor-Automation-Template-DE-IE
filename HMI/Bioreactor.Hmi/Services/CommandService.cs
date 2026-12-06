using System.Text.Json;
using Bioreactor.Core;
using StackExchange.Redis;

namespace Bioreactor.Hmi.Services;

/// <summary>
/// Submits operator commands to the active collector over Redis and awaits the outcome
/// (FR-HMI-05). The HMI never writes to the PLC directly; only the leader collector does.
/// </summary>
public sealed class CommandService(IConnectionMultiplexer redis)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>Sends a command and waits (bounded) for the collector's result; null on timeout.</summary>
    public async Task<CommandResult?> SendAsync(IReadOnlyList<TagWrite> writes, string user, bool momentary, CancellationToken ct = default)
    {
        var id = Guid.NewGuid().ToString("N");
        var request = new CommandRequest(id, writes, user, DateTime.UtcNow, momentary);
        var db = redis.GetDatabase();

        await db.ListLeftPushAsync(RedisKeys.CommandQueue, JsonSerializer.Serialize(request));

        var resultKey = RedisKeys.CommandResultPrefix + id;
        var deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline)
        {
            var value = await db.StringGetAsync(resultKey);
            if (value.HasValue)
            {
                await db.KeyDeleteAsync(resultKey);
                try { return JsonSerializer.Deserialize<CommandResult>(value.ToString()); }
                catch { return null; }
            }
            try { await Task.Delay(100, ct); }
            catch (OperationCanceledException) { return null; }
        }
        return null;
    }
}
