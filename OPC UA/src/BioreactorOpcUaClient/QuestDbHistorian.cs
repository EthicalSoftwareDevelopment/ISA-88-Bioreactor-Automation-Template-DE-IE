using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading.Channels;
using Bioreactor.Core;
using Microsoft.Extensions.Logging;

namespace BioreactorOpcUaClient;

/// <summary>
/// QuestDB historian via InfluxDB Line Protocol (ILP) over HTTP (<c>POST /write</c>).
/// Requirement FR-HIST-02.
/// </summary>
public sealed class QuestDbHistorian : IHistorian
{
    private readonly HistorianOptions _opts;
    private readonly ILogger<QuestDbHistorian> _log;
    private readonly HttpClient _http = new();
    private readonly Channel<string> _lines = Channel.CreateBounded<string>(
        new BoundedChannelOptions(200_000) { FullMode = BoundedChannelFullMode.DropOldest });
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private volatile bool _healthy = true;

    public QuestDbHistorian(HistorianOptions opts, ILogger<QuestDbHistorian> log)
    {
        _opts = opts;
        _log = log;
        if (!_opts.QuestDbUrl.EndsWith('/')) _opts.QuestDbUrl += "/";
        _http.Timeout = TimeSpan.FromSeconds(5);
    }

    public string Name => "QuestDB";

    public bool IsHealthy => _healthy;

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
        _log.LogInformation("QuestDB historian -> {Url} (ILP over HTTP).", _opts.QuestDbUrl);
    }

    public void Enqueue(TagSample s)
    {
        var ns = (s.TimestampUtc - DateTime.UnixEpoch).Ticks * 100;
        var fields = new StringBuilder();
        fields.Append($"value_text=\"{EscField(s.Value)}\"");
        if (double.TryParse(s.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
            fields.Append($",value_num={d.ToString(CultureInfo.InvariantCulture)}");
        else if (bool.TryParse(s.Value, out var b))
            fields.Append($",value_bool={(b ? "true" : "false")}");
        _lines.Writer.TryWrite($"TagHistory,tag={EscTag(s.TagName)} {fields},quality=\"{EscField(s.Quality)}\" {ns}");
    }

    public void EnqueueAlarm(AlarmRecord a)
    {
        var ns = (a.TimestampUtc - DateTime.UnixEpoch).Ticks * 100;
        _lines.Writer.TryWrite(
            $"Alarms message=\"{EscField(a.Message)}\",code={a.AlarmCode}i,active={(a.Active ? "true" : "false")},latched={(a.Latched ? "true" : "false")} {ns}");
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var sb = new StringBuilder();
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(1000, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }

            sb.Clear();
            while (sb.Length < 60_000 && _lines.Reader.TryRead(out var line)) sb.Append(line).Append('\n');
            if (sb.Length == 0) continue;
            await SendAsync(sb.ToString(), ct).ConfigureAwait(false);
        }
    }

    private async Task SendAsync(string body, CancellationToken ct)
    {
        try
        {
            using var content = new StringContent(body, Encoding.UTF8, "text/plain");
            using var resp = await _http.PostAsync($"{_opts.QuestDbUrl}write?precision=ns", content, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                if (!_healthy) _log.LogInformation("QuestDB write recovered.");
                _healthy = true;
            }
            else
            {
                _healthy = false;
                _log.LogWarning("QuestDB write returned {Code}; dropping {Len}-char batch (store-and-forward buffering resumes).", (int)resp.StatusCode, body.Length);
            }
        }
        catch (Exception ex)
        {
            _healthy = false;
            _log.LogWarning(ex, "QuestDB write failed; store-and-forward buffering resumes.");
        }
    }

    private static string EscTag(string s) => s.Replace("\\", "\\\\").Replace(" ", "\\ ").Replace(",", "\\,").Replace("=", "\\=");
    private static string EscField(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        if (_loop is not null) { try { await _loop.ConfigureAwait(false); } catch { } }
        _cts?.Dispose();
        _http.Dispose();
    }
}
