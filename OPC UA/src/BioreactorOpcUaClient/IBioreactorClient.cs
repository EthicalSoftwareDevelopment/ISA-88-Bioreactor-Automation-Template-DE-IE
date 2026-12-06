using Opc.Ua;

namespace BioreactorOpcUaClient;

/// <summary>
/// A source of bioreactor tag data. Two implementations are registered for DI:
/// <see cref="OpcUaClientService"/> (real CODESYS OPC UA backend) and
/// <see cref="SimulatedClientService"/> (demo mode). <see cref="FallbackBioreactorClient"/>
/// selects between them and fails over gracefully when the backend is unavailable.
/// </summary>
public interface IBioreactorClient : IAsyncDisposable
{
    /// <summary>Human-readable mode label ("CODESYS OPC UA" or "Simulation (demo)").</summary>
    string Mode { get; }

    bool IsConnected { get; }

    /// <summary>True when the live session dropped and a reconnect is required (false for simulation).</summary>
    bool NeedsReconnect { get; }

    Task StartAsync(CancellationToken cancellationToken);

    Task ReconnectAsync(CancellationToken cancellationToken);

    /// <summary>Write a tag (enforces the write whitelist). Returns the write status.</summary>
    StatusCode Write(string tagName, object value);
}
