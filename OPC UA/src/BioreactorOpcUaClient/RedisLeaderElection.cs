using Bioreactor.Core;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace BioreactorOpcUaClient;

/// <summary>Redis lease-based leader election for active/standby collectors (FR-HA-02/03).</summary>
public sealed class RedisLeaderElection : ILeaderElection, IAsyncDisposable
{
    private readonly RedisOptions _opts;
    private readonly ILogger<RedisLeaderElection> _log;
    private readonly string _id = $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}";
    private ConnectionMultiplexer? _mux;
    private bool _isLeader;

    public RedisLeaderElection(RedisOptions opts, ILogger<RedisLeaderElection> log)
    {
        _opts = opts;
        _log = log;
    }

    public bool IsLeader => _isLeader;

    public async Task<bool> TryAcquireAsync(CancellationToken cancellationToken)
    {
        if (!_opts.Enabled) { _isLeader = true; return true; }

        try
        {
            _mux ??= await ConnectionMultiplexer.ConnectAsync(_opts.ConnectionString).ConfigureAwait(false);
            var db = _mux.GetDatabase();
            var lease = TimeSpan.FromSeconds(Math.Max(2, _opts.LeaderLeaseSeconds));

            if (_isLeader)
            {
                var current = await db.StringGetAsync(RedisKeys.LeaderKey).ConfigureAwait(false);
                if (current == _id)
                {
                    await db.KeyExpireAsync(RedisKeys.LeaderKey, lease).ConfigureAwait(false);
                    return true;
                }
                _isLeader = false;   // lost the lease
            }

            _isLeader = await db.StringSetAsync(RedisKeys.LeaderKey, _id, lease, When.NotExists).ConfigureAwait(false);
            if (_isLeader) _log.LogInformation("Acquired leadership (lease {Lease}s).", lease.TotalSeconds);
            return _isLeader;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Leader election error.");
            _isLeader = false;
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_mux is not null)
        {
            if (_isLeader)
            {
                try
                {
                    var db = _mux.GetDatabase();
                    if ((string?)await db.StringGetAsync(RedisKeys.LeaderKey).ConfigureAwait(false) == _id)
                        await db.KeyDeleteAsync(RedisKeys.LeaderKey).ConfigureAwait(false);
                }
                catch { /* ignore */ }
            }
            await _mux.DisposeAsync().ConfigureAwait(false);
        }
    }
}
