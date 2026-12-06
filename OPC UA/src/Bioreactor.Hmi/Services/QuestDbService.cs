namespace Bioreactor.Hmi.Services;

/// <summary>Queries the QuestDB historian via its REST SQL API (<c>GET /exec</c>). FR-HMI-02.</summary>
public sealed class QuestDbService
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public QuestDbService(HttpClient http, IConfiguration config)
    {
        _http = http;
        _baseUrl = (config.GetValue<string>("Historian:QuestDbUrl") ?? "http://localhost:9000").TrimEnd('/');
    }

    public Task<string> QueryAsync(string sql, CancellationToken ct = default)
        => _http.GetStringAsync($"{_baseUrl}/exec?query={Uri.EscapeDataString(sql)}", ct);
}
