using Microsoft.Extensions.Logging;
using Opc.Ua;

namespace BioreactorOpcUaClient;

/// <summary>
/// Demo-mode data source: generates plausible values for the configured tags on a
/// timer (no CODESYS backend). Registered in DI and selected when DemoMode is set
/// (or when the CODESYS backend cannot be reached).
/// </summary>
public sealed class SimulatedClientService : IBioreactorClient
{
    private readonly AppConfig _cfg;
    private readonly SqliteHistoryStore _store;
    private readonly ILogger<SimulatedClientService> _log;

    private readonly Dictionary<string, TagDefinition> _tagsByName = new();
    private readonly Dictionary<string, object> _written = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private int _tick;

    public SimulatedClientService(AppConfig cfg, SqliteHistoryStore store, ILogger<SimulatedClientService> log)
    {
        _cfg = cfg;
        _store = store;
        _log = log;
        foreach (var t in cfg.Tags) _tagsByName[t.Name] = t;
    }

    public string Mode => "Simulation (demo)";

    public bool IsConnected => true;

    public bool NeedsReconnect => false;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _log.LogWarning("DEMO MODE: simulating {Count} tag(s) every {Interval} ms (no CODESYS backend).",
            _cfg.Tags.Count, _cfg.OpcUa.PublishingIntervalMs);

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loop = Task.Run(() => LoopAsync(_cts.Token));
        return Task.CompletedTask;
    }

    public Task ReconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public StatusCode Write(string tagName, object value)
    {
        if (!_tagsByName.TryGetValue(tagName, out var tag)) throw new InvalidOperationException($"Unknown tag '{tagName}'.");
        if (!tag.Writable) throw new InvalidOperationException($"Tag '{tagName}' is not writable (write whitelist).");

        _written[tagName] = value;
        _log.LogInformation("[demo] Write {Tag} = {Value} -> Good", tagName, value);
        return StatusCodes.Good;
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var interval = TimeSpan.FromMilliseconds(Math.Max(100, _cfg.OpcUa.PublishingIntervalMs));
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(interval, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }

            try { Emit(); }
            catch (Exception ex) { _log.LogError(ex, "[demo] simulation tick failed."); }
        }
    }

    private void Emit()
    {
        _tick++;
        foreach (var tag in _cfg.Tags)
        {
            var value = _written.TryGetValue(tag.Name, out var w) ? w : Simulate(tag.Name, _tick);
            _store.Enqueue(new TagSample(tag.Name, Format(value), "Good", DateTime.UtcNow));
        }
    }

    // Simple, deterministic waveform so the demo produces live-looking data.
    private static object Simulate(string name, int t) => name switch
    {
        "T1_Temp_Sensor" => Math.Round(20.0 + 10.0 * Math.Sin(t / 12.0), 2),
        "T1_Level_High" => t % 40 >= 20,
        "T1_Level_Low" => t % 40 < 5,
        "Plant_Active" => true,
        "Utilities_OK" => true,
        "Cycle_Complete" => t % 60 == 0,
        "CIP_Complete" => t % 120 == 0,
        "Batch_Count" => 1 + (t / 60),
        "Alarm_Active" => false,
        "Alarm_Code" => 0,
        "Alarm_Message" => string.Empty,
        "Alarm_Latched" => false,
        _ => false
    };

    private static string Format(object? value) => value switch
    {
        null => string.Empty,
        bool b => b ? "true" : "false",
        double d => d.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty
    };

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); } catch { /* ignore */ }
        }
        _cts?.Dispose();
    }
}
