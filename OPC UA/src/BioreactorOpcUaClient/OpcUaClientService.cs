using Bioreactor.Core;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;

namespace BioreactorOpcUaClient;

/// <summary>
/// Connects to the CODESYS OPC UA server, resolves the configured tags,
/// subscribes for data changes, supports guarded writes, and reconnects
/// automatically. Implements FR-CLI-01..13 (client core + resilience).
/// </summary>
public sealed class OpcUaClientService : IBioreactorClient
{
    private readonly AppConfig _cfg;
    private readonly IHistorian _store;
    private readonly ILiveStateStore _live;
    private readonly IActivationGate _gate;
    private readonly object _valueLock = new();
    private readonly ILogger<OpcUaClientService> _log;

    private ApplicationInstance? _application;
    private ApplicationConfiguration? _appConfig;
    private ISession? _session;
    private Subscription? _subscription;

    private readonly Dictionary<string, NodeId> _nodeIds = new();
    private readonly Dictionary<string, TagDefinition> _tagsByName = new();
    private readonly Dictionary<string, object?> _lastValue = new();

    private readonly SemaphoreSlim _reconnectGate = new(1, 1);
    private volatile bool _reconnectRequired;
    private volatile bool _shutdown;

    // Last-known alarm fields (correlated into a single Alarms row on Alarm_Active change).
    private int _lastAlarmCode;
    private string _lastAlarmMessage = string.Empty;
    private bool _lastAlarmLatched;
    private bool _haveAlarmState;
    private bool _wasAlarmActive;

    public OpcUaClientService(AppConfig cfg, IHistorian store, ILiveStateStore live, IActivationGate gate, ILogger<OpcUaClientService> log)
    {
        _cfg = cfg;
        _store = store;
        _live = live;
        _gate = gate;
        _log = log;
        foreach (var t in cfg.Tags) _tagsByName[t.Name] = t;
    }

    public string Mode => "CODESYS OPC UA";

    public bool IsConnected => _session?.Connected ?? false;

    public bool NeedsReconnect => _reconnectRequired;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _appConfig = BuildConfiguration();

        var useSecurity = !string.Equals(_cfg.OpcUa.SecurityPolicy, "None", StringComparison.OrdinalIgnoreCase);
        if (useSecurity)
        {
            _application = new ApplicationInstance
            {
                ApplicationName = "BioreactorOpcUaClient",
                ApplicationType = ApplicationType.Client,
                ApplicationConfiguration = _appConfig
            };
            await _application.CheckApplicationInstanceCertificate(false, 0).ConfigureAwait(false);
        }

        await ConnectAsync().ConfigureAwait(false);
        Subscribe();
    }

    private ApplicationConfiguration BuildConfiguration()
    {
        var pki = System.IO.Path.Combine(AppContext.BaseDirectory, "pki");

        var config = new ApplicationConfiguration
        {
            ApplicationName = "BioreactorOpcUaClient",
            ApplicationUri = "urn:localhost:BioreactorOpcUaClient",
            ProductUri = "urn:Bioreactor:OpcUaClient",
            ApplicationType = ApplicationType.Client,
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = System.IO.Path.Combine(pki, "own"),
                    SubjectName = "CN=BioreactorOpcUaClient"
                },
                TrustedPeerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = System.IO.Path.Combine(pki, "trusted") },
                TrustedIssuerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = System.IO.Path.Combine(pki, "issuer") },
                RejectedCertificateStore = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = System.IO.Path.Combine(pki, "rejected") },
                AutoAcceptUntrustedCertificates = _cfg.OpcUa.AcceptUntrustedCertificates,
                AddAppCertToTrustedStore = false
            },
            ClientConfiguration = new ClientConfiguration
            {
                DefaultSessionTimeout = _cfg.OpcUa.SessionTimeoutMs
            },
            TransportQuotas = new TransportQuotas { OperationTimeout = 15_000 },
            TraceConfiguration = new TraceConfiguration()
        };

        config.Validate(ApplicationType.Client).GetAwaiter().GetResult();

        var validator = new CertificateValidator();
        validator.CertificateValidation += OnCertificateValidation;
        config.CertificateValidator = validator;
        validator.Update(config.SecurityConfiguration).GetAwaiter().GetResult();

        return config;
    }

    private void OnCertificateValidation(CertificateValidator sender, CertificateValidationEventArgs e)
    {
        if (_cfg.OpcUa.AcceptUntrustedCertificates && e.Error.StatusCode == StatusCodes.BadCertificateUntrusted)
        {
            e.Accept = true;
            _log.LogWarning("Accepted an UNTRUSTED server certificate (lab mode only).");
        }
    }

    private async Task ConnectAsync()
    {
        var config = _appConfig!;
        var useSecurity = !string.Equals(_cfg.OpcUa.SecurityPolicy, "None", StringComparison.OrdinalIgnoreCase);

        var endpointDescription = CoreClientUtils.SelectEndpoint(config, _cfg.OpcUa.EndpointUrl, useSecurity);
        var endpointConfiguration = EndpointConfiguration.Create(config);
        endpointConfiguration.OperationTimeout = 10_000;
        var endpoint = new ConfiguredEndpoint(null, endpointDescription, endpointConfiguration);

        IUserIdentity identity = new UserIdentity();
        if (!string.IsNullOrEmpty(_cfg.OpcUa.Username))
        {
            identity = new UserIdentity(_cfg.OpcUa.Username, _cfg.OpcUa.Password ?? string.Empty);
        }

        _session = await Session.Create(
            config,
            endpoint,
            updateBeforeConnect: false,
            sessionName: "BioreactorOpcUaClient",
            (uint)_cfg.OpcUa.SessionTimeoutMs,
            identity,
            preferredLocales: null).ConfigureAwait(false);

        _session.KeepAlive += OnKeepAlive;

        _log.LogInformation("Connected to {Url} (security={Policy}/{Mode}).",
            _cfg.OpcUa.EndpointUrl, endpointDescription.SecurityPolicyUri, endpointDescription.SecurityMode);

        ResolveNodeIds();
    }

    private void ResolveNodeIds()
    {
        _nodeIds.Clear();
        foreach (var tag in _cfg.Tags)
        {
            if (string.IsNullOrWhiteSpace(tag.NodeId))
            {
                _log.LogWarning("Tag '{Name}' has no NodeId; skipping.", tag.Name);
                continue;
            }
            try
            {
                _nodeIds[tag.Name] = NodeId.Parse(tag.NodeId);
            }
            catch (Exception ex)
            {
                _log.LogWarning("Tag '{Name}' has an invalid NodeId '{NodeId}' ({Message}).", tag.Name, tag.NodeId, ex.Message);
            }
        }
        _log.LogInformation("Resolved {Count} of {Total} configured tag(s).", _nodeIds.Count, _cfg.Tags.Count);
    }

    private void Subscribe()
    {
        if (_session is null) return;

        _subscription = new Subscription(_session.DefaultSubscription)
        {
            DisplayName = "BioreactorSubscription",
            PublishingInterval = _cfg.OpcUa.PublishingIntervalMs,
            MaxNotificationsPerPublish = 0,
            PublishingEnabled = true,
            TimestampsToReturn = TimestampsToReturn.Both
        };

        foreach (var tag in _cfg.Tags)
        {
            if (!_nodeIds.TryGetValue(tag.Name, out var nodeId)) continue;

            var item = new MonitoredItem(_subscription.DefaultItem)
            {
                DisplayName = tag.Name,
                StartNodeId = nodeId,
                AttributeId = Attributes.Value,
                SamplingInterval = _cfg.OpcUa.PublishingIntervalMs,
                QueueSize = 10,
                DiscardOldest = true,
                Handle = tag
            };
            item.Notification += OnMonitoredItemNotification;
            _subscription.AddItem(item);
        }

        _session.AddSubscription(_subscription);
        _subscription.Create();
        _subscription.ApplyChanges();

        _log.LogInformation("Subscribed to {Count} monitored item(s) at {Interval} ms.",
            _subscription.MonitoredItemCount, _cfg.OpcUa.PublishingIntervalMs);
    }

    private void OnMonitoredItemNotification(MonitoredItem item, MonitoredItemNotificationEventArgs e)
    {
        try
        {
            if (item.Handle is not TagDefinition tag) return;
            foreach (var value in item.DequeueValues())
            {
                RecordValue(tag, value);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Error while handling a data-change notification.");
        }
    }

    private void RecordValue(TagDefinition tag, DataValue dv)
    {
        object? raw = Unwrap(dv.Value);
        var quality = StatusCode.IsGood(dv.StatusCode) ? "Good" : dv.StatusCode.ToString();
        var timestamp = dv.SourceTimestamp != DateTime.MinValue ? dv.SourceTimestamp.ToUniversalTime() : DateTime.UtcNow;

        if (!_gate.IsActive) return;   // standby: no historian/live writes (FR-HA-06)

        // Deadband / change-only filter (FR-DB-06)
        lock (_valueLock)
        {
            if (tag.Deadband > 0 && _lastValue.TryGetValue(tag.Name, out var prev)
                && TryToDouble(prev, out var pd) && TryToDouble(raw, out var cd) && Math.Abs(cd - pd) < tag.Deadband)
            {
                return;
            }
            _lastValue[tag.Name] = raw;
        }

        var formatted = FormatValue(raw);
        _store.Enqueue(new TagSample(tag.Name, formatted, quality, timestamp));
        _live.Publish(new LiveTag(tag.Name, formatted, quality, timestamp));

        if (tag.Name.StartsWith("Alarm_", StringComparison.Ordinal))
        {
            TrackAlarm(tag.Name, raw, timestamp);
        }
    }

    private void TrackAlarm(string tagName, object? raw, DateTime timestamp)
    {
        switch (tagName)
        {
            case "Alarm_Code": _lastAlarmCode = Convert.ToInt32(raw ?? 0); break;
            case "Alarm_Message": _lastAlarmMessage = raw?.ToString() ?? string.Empty; break;
            case "Alarm_Latched": _lastAlarmLatched = raw is bool b && b; break;
            case "Alarm_Active":
                var active = raw is bool a && a;
                if (!_haveAlarmState || active != _wasAlarmActive)
                {
                    _store.EnqueueAlarm(new AlarmRecord(
                        timestamp, _lastAlarmCode, _lastAlarmMessage, active, _lastAlarmLatched));
                    _live.PublishAlarm(new AlarmState(_lastAlarmCode, _lastAlarmMessage, active, _lastAlarmLatched));
                    _wasAlarmActive = active;
                    _haveAlarmState = true;
                    _log.LogInformation("Alarm state change: active={Active} code={Code} '{Message}'.", active, _lastAlarmCode, _lastAlarmMessage);
                }
                break;
        }
    }

    /// <summary>Read a tag's current value (diagnostics / initial snapshot).</summary>
    public DataValue Read(string tagName)
    {
        if (_session is null) throw new InvalidOperationException("Not connected.");
        if (!_nodeIds.TryGetValue(tagName, out var nodeId)) throw new InvalidOperationException($"Unknown tag '{tagName}'.");
        return _session.ReadValue(nodeId);
    }

    /// <summary>Write a tag, enforcing the write whitelist (FR-CLI-07 / FR-CLI-13).</summary>
    public StatusCode Write(string tagName, object value)
    {
        if (!_gate.IsActive) throw new InvalidOperationException("Not the active collector; writes are disabled (FR-HA-06).");
        if (_session is null) throw new InvalidOperationException("Not connected.");
        if (!_tagsByName.TryGetValue(tagName, out var tag)) throw new InvalidOperationException($"Unknown tag '{tagName}'.");
        if (!tag.Writable) throw new InvalidOperationException($"Tag '{tagName}' is not writable (write whitelist).");
        if (!_nodeIds.TryGetValue(tagName, out var nodeId)) throw new InvalidOperationException($"Tag '{tagName}' is not resolved.");

        var writeValue = new WriteValue
        {
            NodeId = nodeId,
            AttributeId = Attributes.Value,
            Value = new DataValue(new Variant(value))
        };

        _session.Write(null, new WriteValueCollection { writeValue }, out StatusCodeCollection results, out DiagnosticInfoCollection _);

        var status = results[0];
        _log.LogInformation("Write {Tag} = {Value} -> {Status}", tagName, value, status);
        return status;
    }

    private void OnKeepAlive(ISession session, KeepAliveEventArgs e)
    {
        if (ServiceResult.IsBad(e.Status))
        {
            _log.LogWarning("Keep-alive failed ({Status}); scheduling a reconnect.", e.Status);
            _reconnectRequired = true;
        }
    }

    public async Task ReconnectAsync(CancellationToken cancellationToken)
    {
        if (!await _reconnectGate.WaitAsync(0).ConfigureAwait(false)) return;
        try
        {
            CloseSession();
            for (var attempt = 1; attempt <= 10 && !_shutdown && !cancellationToken.IsCancellationRequested; attempt++)
            {
                var delaySeconds = Math.Min(30, Math.Pow(2, attempt));
                _log.LogInformation("Reconnect attempt {Attempt} in {Delay}s...", attempt, delaySeconds);
                try { await Task.Delay(TimeSpan.FromSeconds(delaySeconds), cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                try
                {
                    await ConnectAsync().ConfigureAwait(false);
                    Subscribe();
                    _reconnectRequired = false;
                    _log.LogInformation("Reconnected.");
                    return;
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "Reconnect attempt {Attempt} failed.", attempt);
                }
            }
        }
        finally
        {
            _reconnectGate.Release();
        }
    }

    private void CloseSession()
    {
        try { _subscription?.Delete(true); } catch { /* ignore */ }
        try { _session?.Close(); } catch { /* ignore */ }
        try { _session?.Dispose(); } catch { /* ignore */ }
        _subscription = null;
        _session = null;
    }

    private static object? Unwrap(object? value) => value is Variant variant ? variant.Value : value;

    private static bool TryToDouble(object? value, out double d)
    {
        switch (value)
        {
            case double dd: d = dd; return true;
            case float ff: d = ff; return true;
            case int ii: d = ii; return true;
            case long ll: d = ll; return true;
            case short ss: d = ss; return true;
            default: d = 0; return false;
        }
    }

    private static string FormatValue(object? value) => value switch
    {
        null => string.Empty,
        bool b => b ? "true" : "false",
        double d => d.ToString(System.Globalization.CultureInfo.InvariantCulture),
        float f => f.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty
    };

    public ValueTask DisposeAsync()
    {
        _shutdown = true;
        CloseSession();
        _reconnectGate.Dispose();
        return ValueTask.CompletedTask;
    }
}
