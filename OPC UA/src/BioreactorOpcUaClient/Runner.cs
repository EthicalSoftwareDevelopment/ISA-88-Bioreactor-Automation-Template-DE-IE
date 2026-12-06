using Bioreactor.Core;
using Microsoft.Extensions.Logging;

namespace BioreactorOpcUaClient;

/// <summary>Host loop: start persistence + the selected client, keep reconnecting, shut down cleanly.</summary>
public sealed class Runner
{
    private readonly IBioreactorClient _client;
    private readonly IHistorian _store;
    private readonly ILiveStateStore _live;
    private readonly ILeaderElection _leader;
    private readonly RedisOptions _redis;
    private readonly ILogger<Runner> _log;

    public Runner(IBioreactorClient client, IHistorian store, ILiveStateStore live, ILeaderElection leader, RedisOptions redis, ILogger<Runner> log)
    {
        _client = client;
        _store = store;
        _live = live;
        _leader = leader;
        _redis = redis;
        _log = log;
    }

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        _store.Start();
        _live.Start();

        var leader = !_redis.Enabled;
        if (!_redis.Enabled) _log.LogWarning("Redis disabled: running as a single active collector.");

        while (!cancellationToken.IsCancellationRequested && !leader)
        {
            leader = await _leader.TryAcquireAsync(cancellationToken).ConfigureAwait(false);
            if (!leader)
            {
                _log.LogInformation("Standby: waiting for leadership...");
                try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _redis.LeaderLeaseSeconds)), cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }

        if (!cancellationToken.IsCancellationRequested)
        {
            await _client.StartAsync(cancellationToken).ConfigureAwait(false);
            _log.LogInformation("Active collector: running in {Mode} mode. Press Ctrl+C to stop.", _client.Mode);
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            try { await Task.Delay(1000, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }

            if (_client.NeedsReconnect) await _client.ReconnectAsync(cancellationToken).ConfigureAwait(false);

            if (_redis.Enabled && !await _leader.TryAcquireAsync(cancellationToken).ConfigureAwait(false))
            {
                _log.LogWarning("Lost leadership (another collector is active).");
            }
        }

        await _client.DisposeAsync().ConfigureAwait(false);
        await _store.DisposeAsync().ConfigureAwait(false);
        await _live.DisposeAsync().ConfigureAwait(false);
        await _leader.DisposeAsync().ConfigureAwait(false);
        _log.LogInformation("Stopped cleanly.");
        return 0;
    }
}
