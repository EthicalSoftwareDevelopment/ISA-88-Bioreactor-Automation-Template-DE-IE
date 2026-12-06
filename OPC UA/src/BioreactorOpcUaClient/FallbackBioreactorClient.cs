using Microsoft.Extensions.Logging;
using Opc.Ua;

namespace BioreactorOpcUaClient;

/// <summary>
/// Selects the active <see cref="IBioreactorClient"/>:
/// <list type="bullet">
/// <item>DemoMode = true  → simulation (CODESYS backend not used).</item>
/// <item>DemoMode = false → CODESYS OPC UA; if the connect fails, fails over to
/// simulation so the app keeps running (graceful failure).</item>
/// </list>
/// </summary>
public sealed class FallbackBioreactorClient : IBioreactorClient
{
    private readonly OpcUaClientService _real;
    private readonly SimulatedClientService _demo;
    private readonly OpcUaOptions _options;
    private readonly ILogger<FallbackBioreactorClient> _log;
    private IBioreactorClient _active;

    public FallbackBioreactorClient(
        OpcUaClientService real,
        SimulatedClientService demo,
        AppConfig config,
        ILogger<FallbackBioreactorClient> log)
    {
        _real = real;
        _demo = demo;
        _options = config.OpcUa;
        _log = log;
        _active = demo; // until StartAsync decides
    }

    public string Mode => _active.Mode;

    public bool IsConnected => _active.IsConnected;

    public bool NeedsReconnect => _active.NeedsReconnect;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_options.DemoMode)
        {
            _log.LogWarning("DemoMode enabled: running with SIMULATED data (CODESYS backend not used).");
            _active = _demo;
        }
        else
        {
            try
            {
                _active = _real;
                await _real.StartAsync(cancellationToken).ConfigureAwait(false);
                _log.LogInformation("Connected to the CODESYS OPC UA backend.");
                return;
            }
            catch (Exception ex)
            {
                // Fail gracefully: do not crash — fall back to the demo simulation.
                _log.LogError(ex, "Could not connect to the CODESYS OPC UA backend.");
                _log.LogWarning("Falling back to DEMO MODE (SIMULATED data).");
                _active = _demo;
            }
        }

        await _active.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task ReconnectAsync(CancellationToken cancellationToken) => _active.ReconnectAsync(cancellationToken);

    public StatusCode Write(string tagName, object value) => _active.Write(tagName, value);

    public async ValueTask DisposeAsync()
    {
        await _real.DisposeAsync().ConfigureAwait(false);
        await _demo.DisposeAsync().ConfigureAwait(false);
    }
}
