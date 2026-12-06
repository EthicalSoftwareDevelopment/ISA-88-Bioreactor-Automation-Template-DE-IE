using Bioreactor.Core;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace BioreactorOpcUaClient;

/// <summary>
/// Store-and-forward decorator (FR-HIST-04). While the primary historian is healthy it
/// forwards directly; otherwise it spills to a LOCAL SQLite file (durable across restarts)
/// and drains back to the primary on recovery.
/// </summary>
public sealed class BufferedHistorian : IHistorian
{
    private readonly IHistorian _primary;
    private readonly HistorianOptions _opts;
    private readonly ILogger<BufferedHistorian> _log;
    private readonly object _gate = new();
    private SqliteConnection? _spill;
    private long _spilled;
    private int _sinceTrim;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public BufferedHistorian(IHistorian primary, HistorianOptions opts, ILogger<BufferedHistorian> log)
    {
        _primary = primary;
        _opts = opts;
        _log = log;
    }

    public string Name => $"Buffered({_primary.Name})";

    public bool IsHealthy => _primary.IsHealthy;

    public void Start()
    {
        _primary.Start();
        OpenSpill();
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
        _log.LogInformation("Store-and-forward spill at {Path}.", _opts.SpillPath);
    }

    private void OpenSpill()
    {
        try
        {
            var full = System.IO.Path.GetFullPath(_opts.SpillPath);
            var dir = System.IO.Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            _spill = new SqliteConnection($"Data Source={full}");
            _spill.Open();
            using var cmd = _spill.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS Spill (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Kind INTEGER NOT NULL,        -- 0 = sample, 1 = alarm
    Ts TEXT NOT NULL, Tag TEXT, Val TEXT, Qual TEXT,
    Code INTEGER, Msg TEXT, Active INTEGER, Latched INTEGER
);";
            cmd.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Failed to open store-and-forward spill; buffering disabled.");
            _spill = null;
        }
    }

    public void Enqueue(TagSample s)
    {
        if (_primary.IsHealthy) { _primary.Enqueue(s); return; }
        lock (_gate) Insert(0, s.TimestampUtc, s.TagName, s.Value, s.Quality, 0, null, 0, 0);
    }

    public void EnqueueAlarm(AlarmRecord a)
    {
        if (_primary.IsHealthy) { _primary.EnqueueAlarm(a); return; }
        lock (_gate) Insert(1, a.TimestampUtc, null, null, null, a.AlarmCode, a.Message, a.Active ? 1 : 0, a.Latched ? 1 : 0);
    }

    private void Insert(int kind, DateTime ts, string? tag, string? val, string? qual, int code, string? msg, int active, int latched)
    {
        if (_spill is null) return;
        using var cmd = _spill.CreateCommand();
        cmd.CommandText = "INSERT INTO Spill (Kind,Ts,Tag,Val,Qual,Code,Msg,Active,Latched) VALUES ($k,$ts,$tag,$val,$q,$code,$msg,$a,$l)";
        cmd.Parameters.AddWithValue("$k", kind);
        cmd.Parameters.AddWithValue("$ts", ts.ToString("O"));
        cmd.Parameters.AddWithValue("$tag", (object?)tag ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$val", (object?)val ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$q", (object?)qual ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$code", code);
        cmd.Parameters.AddWithValue("$msg", (object?)msg ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$a", active);
        cmd.Parameters.AddWithValue("$l", latched);
        cmd.ExecuteNonQuery();
        if (++_sinceTrim >= 256) { _sinceTrim = 0; Trim(); }
    }

    private void Trim()
    {
        if (_spill is null || _opts.BufferCapacity <= 0) return;
        using var cmd = _spill.CreateCommand();
        cmd.CommandText = "DELETE FROM Spill WHERE Id <= (SELECT MAX(Id) FROM Spill) - $cap;";
        cmd.Parameters.AddWithValue("$cap", _opts.BufferCapacity);
        var removed = cmd.ExecuteNonQuery();
        if (removed > 0) _log.LogWarning("Store-and-forward spill over capacity: dropped {Count} oldest row(s).", removed);
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(1000, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            if (!_primary.IsHealthy) continue;
            Drain();
        }
    }

    private void Drain()
    {
        if (_spill is null) return;

        var rows = new List<(long Id, int Kind, DateTime Ts, string? Tag, string? Val, string? Qual, int Code, string? Msg, bool Active, bool Latched)>();
        lock (_gate)
        {
            using var cmd = _spill.CreateCommand();
            cmd.CommandText = "SELECT Id,Kind,Ts,Tag,Val,Qual,Code,Msg,Active,Latched FROM Spill ORDER BY Id LIMIT 5000";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                rows.Add((
                    r.GetInt64(0), r.GetInt32(1),
                    DateTime.TryParse(r.GetString(2), null, System.Globalization.DateTimeStyles.RoundtripKind, out var ts) ? ts : DateTime.UtcNow,
                    r.IsDBNull(3) ? null : r.GetString(3),
                    r.IsDBNull(4) ? null : r.GetString(4),
                    r.IsDBNull(5) ? null : r.GetString(5),
                    r.IsDBNull(6) ? 0 : r.GetInt32(6),
                    r.IsDBNull(7) ? null : r.GetString(7),
                    r.IsDBNull(8) ? false : r.GetInt32(8) == 1,
                    r.IsDBNull(9) ? false : r.GetInt32(9) == 1));
            }
        }
        if (rows.Count == 0) return;

        foreach (var row in rows)
        {
            if (row.Kind == 0) _primary.Enqueue(new TagSample(row.Tag ?? string.Empty, row.Val ?? string.Empty, row.Qual ?? string.Empty, row.Ts));
            else _primary.EnqueueAlarm(new AlarmRecord(row.Ts, row.Code, row.Msg ?? string.Empty, row.Active, row.Latched));
        }

        lock (_gate)
        {
            using var cmd = _spill!.CreateCommand();
            cmd.CommandText = $"DELETE FROM Spill WHERE Id <= {rows[^1].Id}";   // ids are monotonic
            cmd.ExecuteNonQuery();
        }
        _spilled += rows.Count;
        _log.LogInformation("Store-and-forward: flushed {Count} spilled row(s) to {Store} ({Total} total).", rows.Count, _primary.Name, _spilled);
    }

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        if (_loop is not null) { try { await _loop.ConfigureAwait(false); } catch { } }
        lock (_gate) { try { _spill?.Dispose(); } catch { } }
        _cts?.Dispose();
        await _primary.DisposeAsync().ConfigureAwait(false);
    }
}
