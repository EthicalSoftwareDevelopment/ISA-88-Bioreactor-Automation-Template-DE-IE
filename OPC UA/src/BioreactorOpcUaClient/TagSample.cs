namespace BioreactorOpcUaClient;

/// <summary>A single timestamped value captured from OPC UA, ready for persistence.</summary>
public readonly record struct TagSample(
    string TagName,
    string Value,
    string Quality,
    DateTime TimestampUtc);
