using Microsoft.Extensions.Logging;

namespace BioreactorOpcUaClient;

/// <summary>Host loop: start persistence + the selected client, keep reconnecting, shut down cleanly.</summary>
public sealed class Runner
{
    private readonly IBioreactorClient _client;
    private readonly SqliteHistoryStore _store;
    private readonly ILogger<Runner> _log;

    public Runner(IBioreactorClient client, SqliteHistoryStore store, ILogger<Runner> log)
    {
        _client = client;
        _store = store;
        _log = log;
    }

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        _store.Start();

        await _client.StartAsync(cancellationToken).ConfigureAwait(false);
        _log.LogInformation("Running in {Mode} mode. Press Ctrl+C to stop.", _client.Mode);

        while (!cancellationToken.IsCancellationRequested)
        {
            try { await Task.Delay(1000, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }

            if (_client.NeedsReconnect)
            {
                await _client.ReconnectAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await _client.DisposeAsync().ConfigureAwait(false);
        await _store.DisposeAsync().ConfigureAwait(false);
        _log.LogInformation("Stopped cleanly.");
        return 0;
    }
}
