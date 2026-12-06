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
    private readonly IActivationGate _gate;
    private readonly ICommandSink _commands;
    private readonly RedisOptions _redis;
    private readonly ILogger<Runner> _log;
    private bool _started;

    public Runner(IBioreactorClient client, IHistorian store, ILiveStateStore live, ILeaderElection leader, IActivationGate gate, ICommandSink commands, RedisOptions redis, ILogger<Runner> log)
    {
        _client = client;
        _store = store;
        _live = live;
        _leader = leader;
        _gate = gate;
        _commands = commands;
        _redis = redis;
        _log = log;
    }

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        _store.Start();
        _live.Start();
        _commands.Start();

        if (!_redis.Enabled)
        {
            _log.LogWarning("Redis disabled: running as a single active collector.");
            _gate.SetActive(true);
            await ActivateAsync(cancellationToken).ConfigureAwait(false);
            await RunWhileLeaderAsync(_ => Task.FromResult(true), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (!await AcquireLeadershipAsync(cancellationToken).ConfigureAwait(false)) break;
                _gate.SetActive(true);
                await ActivateAsync(cancellationToken).ConfigureAwait(false);
                await RunWhileLeaderAsync(_leader.TryAcquireAsync, cancellationToken).ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested) break;
                _gate.SetActive(false);
                _log.LogWarning("Lost leadership: switched to STANDBY (writes gated).");
            }
        }

        await _client.DisposeAsync().ConfigureAwait(false);
        await _store.DisposeAsync().ConfigureAwait(false);
        await _live.DisposeAsync().ConfigureAwait(false);
        await _leader.DisposeAsync().ConfigureAwait(false);
        await _commands.DisposeAsync().ConfigureAwait(false);
        _log.LogInformation("Stopped cleanly.");
        return 0;
    }

    private async Task ActivateAsync(CancellationToken cancellationToken)
    {
        if (_started)
        {
            _log.LogInformation("Active collector: resumed as leader ({Mode}).", _client.Mode);
            return;
        }
        await _client.StartAsync(cancellationToken).ConfigureAwait(false);
        _started = true;
        _log.LogInformation("Active collector: started in {Mode} mode. Press Ctrl+C to stop.", _client.Mode);
    }

    private async Task<bool> AcquireLeadershipAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (await _leader.TryAcquireAsync(cancellationToken).ConfigureAwait(false)) return true;
            _log.LogInformation("Standby: waiting for leadership...");
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _redis.LeaderLeaseSeconds)), cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { return false; }
        }
        return false;
    }

    private async Task RunWhileLeaderAsync(Func<CancellationToken, Task<bool>> renew, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try { await Task.Delay(1000, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }

            if (_client.NeedsReconnect) await _client.ReconnectAsync(cancellationToken).ConfigureAwait(false);

            if (_redis.Enabled && !await renew(cancellationToken).ConfigureAwait(false)) return;
        }
    }
}
