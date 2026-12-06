using Bioreactor.Core;
using Microsoft.Extensions.Logging;
using Opc.Ua;

namespace BioreactorOpcUaClient;

/// <summary>
/// Demo-mode data source (DI: <see cref="IBioreactorClient"/>). Advances
/// <see cref="PlcSimulator"/> one scan per interval and publishes the same tag
/// surface as the CODESYS application — no backend required.
/// </summary>
public sealed class SimulatedClientService : IBioreactorClient
{
    private readonly AppConfig _cfg;
    private readonly IHistorian _store;
    private readonly ILiveStateStore _live;
    private readonly IActivationGate _gate;
    private readonly ILogger<SimulatedClientService> _log;
    private readonly Dictionary<string, TagDefinition> _tagsByName = new();
    private readonly PlcSimulator _sim = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private int _scan;

    public SimulatedClientService(AppConfig cfg, IHistorian store, ILiveStateStore live, IActivationGate gate, ILogger<SimulatedClientService> log)
    {
        _cfg = cfg;
        _store = store;
        _live = live;
        _gate = gate;
        _log = log;
        foreach (var t in cfg.Tags) _tagsByName[t.Name] = t;
    }

    public string Mode => "Simulation (demo)";

    public bool IsConnected => true;

    public bool NeedsReconnect => false;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _log.LogWarning("DEMO MODE: simulating the CODESYS control surface ({Count} tag(s), scan {Interval} ms).",
            _cfg.Tags.Count, _cfg.OpcUa.PublishingIntervalMs);

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loop = Task.Run(() => LoopAsync(_cts.Token));
        return Task.CompletedTask;
    }

    public Task ReconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public StatusCode Write(string tagName, object value)
    {
        if (!_gate.IsActive) throw new InvalidOperationException("Not the active collector; writes are disabled (FR-HA-06).");
        if (!_tagsByName.TryGetValue(tagName, out var tag)) throw new InvalidOperationException($"Unknown tag '{tagName}'.");
        if (!tag.Writable) throw new InvalidOperationException($"Tag '{tagName}' is not writable (write whitelist).");

        _sim.SetInput(tagName, value);   // drives the model (not just echoed)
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

            if (!_gate.IsActive) continue;   // standby: no historian/live writes (FR-HA-06)

            try
            {
                _sim.Step();
                var now = DateTime.UtcNow;
                foreach (var tag in _cfg.Tags)
                {
                    var formatted = Format(_sim.GetValue(tag.Name));
                    _store.Enqueue(new TagSample(tag.Name, formatted, "Good", now));
                    _live.Publish(new LiveTag(tag.Name, formatted, "Good", now));
                }

                if (++_scan % 10 == 0)
                {
                    _log.LogInformation(
                        "[demo] cycle={Cycle} fill={Fill} mix={Mix} heat={Heat} disch={Disch} done={Done} cip={Cip} batch={Batch} temp={Temp} hi={Hi} lo={Lo}",
                        _sim.GetValue("Cycle_Active"), _sim.GetValue("Fill_Complete"), _sim.GetValue("Mix_Complete"),
                        _sim.GetValue("Heat_Complete"), _sim.GetValue("Discharge_Complete"), _sim.GetValue("Cycle_Complete"),
                        _sim.GetValue("CIP_Complete"), _sim.GetValue("Batch_Count"), _sim.GetValue("T1_Temp_Sensor"),
                        _sim.GetValue("T1_Level_High"), _sim.GetValue("T1_Level_Low"));
                }
            }
            catch (Exception ex) { _log.LogError(ex, "[demo] simulation tick failed."); }
        }
    }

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
