namespace BioreactorOpcUaClient;

/// <summary>A discrete alarm event persisted by the historian.</summary>
public readonly record struct AlarmRecord(DateTime TimestampUtc, int AlarmCode, string Message, bool Active, bool Latched);

/// <summary>
/// Time-series / alarm persistence abstraction (DI). Implementations: SQLite
/// (dev/offline), QuestDB (production), and <c>BufferedHistorian</c>
/// (store-and-forward decorator). See REQUIREMENTS.md §15.1 (FR-HIST-*).
/// </summary>
public interface IHistorian : IAsyncDisposable
{
    /// <summary>Short name for logs (e.g. "SQLite", "QuestDB").</summary>
    string Name { get; }

    /// <summary>False when the backend is currently unreachable (drives store-and-forward).</summary>
    bool IsHealthy { get; }

    /// <summary>Initialise the store (open connection, schema, background writer).</summary>
    void Start();

    /// <summary>Queue a history sample (non-blocking).</summary>
    void Enqueue(TagSample sample);

    /// <summary>Queue an alarm record (non-blocking).</summary>
    void EnqueueAlarm(AlarmRecord record);
}
