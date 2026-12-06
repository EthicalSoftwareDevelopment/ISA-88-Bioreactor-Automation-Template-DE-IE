namespace Bioreactor.Core;

/// <summary>Redis key schema shared by the collector (writer) and HMI (reader).</summary>
public static class RedisKeys
{
    public const string LiveHash = "bioreactor:live";
    public const string LiveTimestamp = "bioreactor:live:ts";
    public const string AlarmsHash = "bioreactor:alarms";
    public const string LeaderKey = "bioreactor:collector:leader";
}

/// <summary>Live tag value published to shared state (Redis) for stateless HMI replicas.</summary>
public readonly record struct LiveTag(string Name, string Value, string Quality, DateTime TimestampUtc);

/// <summary>Current alarm summary published to shared state.</summary>
public readonly record struct AlarmState(int Code, string Message, bool Active, bool Latched);

/// <summary>Shared live-state store (Redis). Implemented by the collector; read by the HMI.</summary>
public interface ILiveStateStore : IAsyncDisposable
{
    void Start();
    void Publish(LiveTag tag);
    void PublishAlarm(AlarmState alarm);
}

/// <summary>Distributed leader election (active/standby collectors).</summary>
public interface ILeaderElection : IAsyncDisposable
{
    bool IsLeader { get; }
    Task<bool> TryAcquireAsync(CancellationToken cancellationToken);
}

/// <summary>Whether this collector is the active leader (gates all writes; FR-HA-06).</summary>
public interface IActivationGate
{
    bool IsActive { get; }
    void SetActive(bool active);
}

/// <summary>Process-local activation flag shared by the collector and its clients.</summary>
public sealed class ActivationGate : IActivationGate
{
    private volatile bool _active;
    public bool IsActive => _active;
    public void SetActive(bool active) => _active = active;
}

/// <summary>Redis connection + leader-lease settings.</summary>
public sealed class RedisOptions
{
    public bool Enabled { get; set; } = true;
    public string ConnectionString { get; set; } = "localhost:6379";
    public int LeaderLeaseSeconds { get; set; } = 5;
}

/// <summary>Historian selection (IHistorian is DI-swappable).</summary>
public sealed class HistorianOptions
{
    /// <summary>"sqlite" (dev/offline) or "questdb" (production).</summary>
    public string Type { get; set; } = "sqlite";

    /// <summary>QuestDB base URL (ILP over HTTP <c>POST /write</c>, SQL <c>GET /exec</c>).</summary>
    public string QuestDbUrl { get; set; } = "http://localhost:9000";

    /// <summary>Store-and-forward buffer capacity (rows) when the historian is down.</summary>
    public int BufferCapacity { get; set; } = 100000;

    /// <summary>Local SQLite file used to spill samples while the historian is down (FR-HIST-04).</summary>
    public string SpillPath { get; set; } = "spill/historian-spill.db";
}
