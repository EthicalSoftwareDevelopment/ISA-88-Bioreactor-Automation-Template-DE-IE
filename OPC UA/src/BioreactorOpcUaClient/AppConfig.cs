using Bioreactor.Core;

namespace BioreactorOpcUaClient;

/// <summary>Root configuration model, bound from appsettings.json.</summary>
public sealed class AppConfig
{
    public OpcUaOptions OpcUa { get; set; } = new();
    public DatabaseOptions Database { get; set; } = new();
    public List<TagDefinition> Tags { get; set; } = new();
    public HistorianOptions Historian { get; set; } = new();
    public RedisOptions Redis { get; set; } = new();
}

/// <summary>OPC UA connection settings. Nothing environment-specific is hard-coded.</summary>
public sealed class OpcUaOptions
{
    public string EndpointUrl { get; set; } = "opc.tcp://localhost:4840";

    /// <summary>
    /// Demo mode: run against simulated data instead of the CODESYS OPC UA backend.
    /// Use when connecting to the CODESYS backend is unavailable (demo / offline).
    /// </summary>
    public bool DemoMode { get; set; }

    /// <summary>SecurityPolicy URI short name: None | Basic256Sha256 | Aes256_Sha256_RsaPss ...</summary>
    public string SecurityPolicy { get; set; } = "None";

    /// <summary>SecurityMode: None | Sign | SignAndEncrypt.</summary>
    public string SecurityMode { get; set; } = "None";

    public string? Username { get; set; }
    public string? Password { get; set; }

    public int SessionTimeoutMs { get; set; } = 60_000;
    public int PublishingIntervalMs { get; set; } = 500;

    /// <summary>LAB ONLY. Accept an untrusted server certificate (never enable in production).</summary>
    public bool AcceptUntrustedCertificates { get; set; }
}

/// <summary>SQLite persistence settings.</summary>
public sealed class DatabaseOptions
{
    public string Path { get; set; } = "data/bioreactor.db";
    public int BatchSize { get; set; } = 200;
    public int FlushIntervalMs { get; set; } = 1_000;
    public int RetentionDays { get; set; } = 30;
    public int QueueCapacity { get; set; } = 100_000;
}

/// <summary>A single tag to publish: how to find it and whether it may be written.</summary>
public sealed class TagDefinition
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Explicit OPC UA NodeId (paste the exact value from UaExpert).</summary>
    public string NodeId { get; set; } = string.Empty;

    /// <summary>Whether the client is allowed to write this node (write whitelist).</summary>
    public bool Writable { get; set; }

    /// <summary>Absolute deadband; a change smaller than this is not persisted (0 = every change).</summary>
    public double Deadband { get; set; }
}
