using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace BioreactorOpcUaClient;

/// <summary>
/// Batched, queue-backed SQLite persistence (WAL, UTC, retention, bounded queue).
/// Implements FR-DB-01..10: writes are decoupled from OPC UA processing.
/// </summary>
public sealed class SqliteHistoryStore : IAsyncDisposable
{
    private readonly DatabaseOptions _options;
    private readonly ILogger<SqliteHistoryStore> _log;

    private readonly object _gate = new();
    private readonly Queue<TagSample> _pending = new();
    private readonly Queue<AlarmRecord> _pendingAlarms = new();
    private long _dropped;

    private SqliteConnection? _connection;
    private CancellationTokenSource? _cts;
    private Task? _worker;

    public SqliteHistoryStore(DatabaseOptions options, ILogger<SqliteHistoryStore> log)
    {
        _options = options;
        _log = log;
    }

    /// <summary>A discrete alarm event (FR-DB-02 / FR-DB-09).</summary>
    public readonly record struct AlarmRecord(DateTime TimestampUtc, int AlarmCode, string Message, bool Active, bool Latched);

    public void Start()
    {
        var fullPath = System.IO.Path.GetFullPath(_options.Path);
        var dir = System.IO.Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        _connection = new SqliteConnection($"Data Source={fullPath}");
        _connection.Open();

        Execute("PRAGMA journal_mode=WAL;");   // FR-DB-04
        CreateSchema();                        // FR-DB-02 / idempotent (FR-DB-08)
        ApplyRetention();                      // FR-DB-07

        _cts = new CancellationTokenSource();
        _worker = Task.Run(() => WorkerLoopAsync(_cts.Token));

        _log.LogInformation(
            "SQLite store started: {Path} (WAL, batch={Batch}, flush={Flush}ms, retention={Days}d, queueCap={Cap}).",
            fullPath, _options.BatchSize, _options.FlushIntervalMs, _options.RetentionDays, _options.QueueCapacity);
    }

    /// <summary>Queue a history sample (non-blocking).</summary>
    public void Enqueue(TagSample sample)
    {
        lock (_gate)
        {
            if (_pending.Count >= _options.QueueCapacity)
            {
                _pending.Dequeue();   // drop-oldest (bounded memory, NFR-05)
                _dropped++;
            }
            _pending.Enqueue(sample);
        }
    }

    /// <summary>Queue an alarm record (non-blocking).</summary>
    public void EnqueueAlarm(AlarmRecord record)
    {
        lock (_gate)
        {
            if (_pendingAlarms.Count < 10_000) _pendingAlarms.Enqueue(record);
        }
    }

    private void CreateSchema()
    {
        Execute(@"
CREATE TABLE IF NOT EXISTS TagHistory (
    Id            INTEGER PRIMARY KEY AUTOINCREMENT,
    TimestampUtc  TEXT    NOT NULL,
    TagName       TEXT    NOT NULL,
    Value         TEXT    NOT NULL,
    Quality       TEXT    NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_TagHistory_Time ON TagHistory(TimestampUtc);
CREATE INDEX IF NOT EXISTS IX_TagHistory_Tag  ON TagHistory(TagName);

CREATE TABLE IF NOT EXISTS Alarms (
    Id            INTEGER PRIMARY KEY AUTOINCREMENT,
    TimestampUtc  TEXT    NOT NULL,
    AlarmCode     INTEGER NOT NULL,
    Message       TEXT    NOT NULL,
    Active        INTEGER NOT NULL,
    Latched       INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_Alarms_Time ON Alarms(TimestampUtc);");
    }

    private void ApplyRetention()
    {
        if (_options.RetentionDays <= 0 || _connection is null) return;
        var cutoff = DateTime.UtcNow.AddDays(-_options.RetentionDays).ToString("O");
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "DELETE FROM TagHistory WHERE TimestampUtc < $cutoff; DELETE FROM Alarms WHERE TimestampUtc < $cutoff;";
        cmd.Parameters.AddWithValue("$cutoff", cutoff);
        var removed = cmd.ExecuteNonQuery();
        if (removed > 0) _log.LogInformation("Retention purge removed {Count} row(s) older than {Days} day(s).", removed, _options.RetentionDays);
    }

    private async Task WorkerLoopAsync(CancellationToken ct)
    {
        var interval = TimeSpan.FromMilliseconds(Math.Max(100, _options.FlushIntervalMs));
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(interval, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            Flush();
        }
        Flush();
    }

    private void Flush()
    {
        List<TagSample> batch;
        List<AlarmRecord> alarms;
        lock (_gate)
        {
            batch = new List<TagSample>(_pending);
            _pending.Clear();
            alarms = new List<AlarmRecord>(_pendingAlarms);
            _pendingAlarms.Clear();
        }

        if (batch.Count > 0)
        {
            try { InsertHistory(batch); }
            catch (Exception ex) { _log.LogError(ex, "Failed to persist {Count} history sample(s).", batch.Count); }
        }
        if (alarms.Count > 0)
        {
            try { InsertAlarms(alarms); }
            catch (Exception ex) { _log.LogError(ex, "Failed to persist {Count} alarm row(s).", alarms.Count); }
        }

        var dropped = Interlocked.Exchange(ref _dropped, 0);
        if (dropped > 0) _log.LogWarning("Dropped {Dropped} sample(s) because the queue was full.", dropped);
    }

    private void InsertHistory(List<TagSample> batch)
    {
        using var tx = _connection!.BeginTransaction();                 // FR-DB-03 (batched, transactional)
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO TagHistory (TimestampUtc, TagName, Value, Quality) VALUES ($ts, $tag, $val, $q);";
        var pTs = cmd.Parameters.Add("$ts", SqliteType.Text);
        var pTag = cmd.Parameters.Add("$tag", SqliteType.Text);
        var pVal = cmd.Parameters.Add("$val", SqliteType.Text);
        var pQ = cmd.Parameters.Add("$q", SqliteType.Text);
        foreach (var s in batch)
        {
            pTs.Value = s.TimestampUtc.ToString("O");                   // FR-DB-05 (UTC)
            pTag.Value = s.TagName;
            pVal.Value = s.Value;
            pQ.Value = s.Quality;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        _log.LogDebug("Persisted {Count} history row(s).", batch.Count);
    }

    private void InsertAlarms(List<AlarmRecord> alarms)
    {
        using var tx = _connection!.BeginTransaction();
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO Alarms (TimestampUtc, AlarmCode, Message, Active, Latched) VALUES ($ts, $code, $msg, $a, $l);";
        var pTs = cmd.Parameters.Add("$ts", SqliteType.Text);
        var pCode = cmd.Parameters.Add("$code", SqliteType.Integer);
        var pMsg = cmd.Parameters.Add("$msg", SqliteType.Text);
        var pA = cmd.Parameters.Add("$a", SqliteType.Integer);
        var pL = cmd.Parameters.Add("$l", SqliteType.Integer);
        foreach (var a in alarms)
        {
            pTs.Value = a.TimestampUtc.ToString("O");
            pCode.Value = a.AlarmCode;
            pMsg.Value = a.Message ?? string.Empty;
            pA.Value = a.Active ? 1 : 0;
            pL.Value = a.Latched ? 1 : 0;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        _log.LogDebug("Persisted {Count} alarm row(s).", alarms.Count);
    }

    private void Execute(string sql)
    {
        using var cmd = _connection!.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        if (_worker is not null)
        {
            try { await _worker.ConfigureAwait(false); } catch { /* ignore */ }
        }
        Flush();   // FR-DB-10 / NFR-10: drain before exit
        _connection?.Dispose();
        _connection = null;
        _cts?.Dispose();
    }
}
