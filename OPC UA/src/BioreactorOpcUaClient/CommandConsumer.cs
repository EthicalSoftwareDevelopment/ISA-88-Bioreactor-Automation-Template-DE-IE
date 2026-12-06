using System.Text.Json;
using Bioreactor.Core;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using StackExchange.Redis;

namespace BioreactorOpcUaClient;

/// <summary>
/// Executes operator commands published by the HMI on a Redis list (FR-HMI-05 → FR-CLI-07).
/// Runs only while this collector is the ACTIVE leader (FR-HA-06), enforces the writable
/// whitelist, and publishes the outcome back to Redis.
/// </summary>
public sealed class CommandConsumer : ICommandSink
{
    private static readonly TimeSpan ResultTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(30);

    private readonly IBioreactorClient _client;
    private readonly IActivationGate _gate;
    private readonly RedisOptions _opts;
    private readonly ILogger<CommandConsumer> _log;

    private IConnectionMultiplexer? _mux;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public CommandConsumer(IBioreactorClient client, IActivationGate gate, RedisOptions opts, ILogger<CommandConsumer> log)
    {
        _client = client;
        _gate = gate;
        _opts = opts;
        _log = log;
    }

    public void Start()
    {
        if (!_opts.Enabled)
        {
            _log.LogInformation("Redis disabled: operator commands are unavailable.");
            return;
        }
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
        _log.LogInformation("Operator command consumer started (queue '{Queue}').", RedisKeys.CommandQueue);
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            var options = ConfigurationOptions.Parse(_opts.ConnectionString);
            options.AbortOnConnectFail = false;
            options.ConnectTimeout = 1000;
            options.SyncTimeout = 1000;
            _mux = await ConnectionMultiplexer.ConnectAsync(options).ConfigureAwait(false);
            var db = _mux.GetDatabase();

            while (!ct.IsCancellationRequested)
            {
                try { await Task.Delay(250, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }

                if (!_gate.IsActive) continue;   // standby / not started: never write (FR-HA-06)

                var payload = await db.ListRightPopAsync(RedisKeys.CommandQueue).ConfigureAwait(false);
                if (!payload.HasValue) continue;

                await ExecuteAsync(db, payload.ToString()).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _log.LogError(ex, "Operator command consumer stopped unexpectedly."); }
    }

    private async Task ExecuteAsync(IDatabase db, string json)
    {
        CommandRequest? req = null;
        try { req = JsonSerializer.Deserialize<CommandRequest>(json); } catch { /* malformed payload */ }

        if (req is null)
        {
            _log.LogWarning("Discarded malformed operator command payload.");
            return;
        }

        if (DateTime.UtcNow - req.RequestedUtc > StaleAfter)
        {
            await PublishAsync(db, new CommandResult(req.Id, false, "expired (collector was not active)", req.User, DateTime.UtcNow)).ConfigureAwait(false);
            _log.LogWarning("Discarded expired command {Id} from {User}.", req.Id, req.User);
            return;
        }

        var ok = true;
        var status = "ok";
        try
        {
            foreach (var w in req.Writes)
            {
                var sc = _client.Write(w.Tag, CommandValue.Parse(w.Value));
                if (StatusCode.IsBad(sc)) { ok = false; status = $"{w.Tag}: {sc}"; break; }
            }

            if (ok && req.Momentary)
            {
                // Pulse: assert, then release, so CODESYS edge-detection works (Ack / Reset).
                await Task.Delay(150).ConfigureAwait(false);
                foreach (var w in req.Writes)
                {
                    if (bool.TryParse(w.Value, out var b) && b) _client.Write(w.Tag, false);
                }
            }
        }
        catch (Exception ex)
        {
            ok = false;
            status = ex.Message;
            _log.LogError(ex, "Operator command {Id} failed.", req.Id);
        }

        await PublishAsync(db, new CommandResult(req.Id, ok, status, req.User, DateTime.UtcNow)).ConfigureAwait(false);
        _log.LogInformation("Command {Id} from {User}: {Status} ({Writes}).", req.Id, req.User, ok ? "OK" : status,
            string.Join(", ", req.Writes.Select(w => $"{w.Tag}={w.Value}")));
    }

    private static Task PublishAsync(IDatabase db, CommandResult result)
        => db.StringSetAsync(RedisKeys.CommandResultPrefix + result.Id, JsonSerializer.Serialize(result), ResultTtl);

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        if (_loop is not null) { try { await _loop.ConfigureAwait(false); } catch { /* ignore */ } }
        if (_mux is not null) { try { await _mux.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ } }
        _cts?.Dispose();
    }
}
