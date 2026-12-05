// See https://aka.ms/new-console-template for more information
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace BioreactorOpcUaClient;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.AddSimpleConsole(options =>
            {
                options.SingleLine = true;
                options.TimestampFormat = "HH:mm:ss ";
            });
            builder.SetMinimumLevel(LogLevel.Information);
        });

        var log = loggerFactory.CreateLogger("Startup");

        try
        {
            var configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
                .Build();

            var appConfig = configuration.Get<AppConfig>() ?? new AppConfig();
            Validate(appConfig);

            var store = new SqliteHistoryStore(appConfig.Database, loggerFactory.CreateLogger<SqliteHistoryStore>());
            store.Start();

            var client = new OpcUaClientService(appConfig, store, loggerFactory.CreateLogger<OpcUaClientService>());

            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

            await client.StartAsync().ConfigureAwait(false);
            log.LogInformation("Client running. Press Ctrl+C to stop.");

            while (!cts.IsCancellationRequested)
            {
                try { await Task.Delay(1000, cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }

                if (client.NeedsReconnect)
                {
                    await client.ReconnectAsync().ConfigureAwait(false);
                }
            }

            await client.DisposeAsync().ConfigureAwait(false);
            await store.DisposeAsync().ConfigureAwait(false);
            log.LogInformation("Stopped cleanly.");
            return 0;
        }
        catch (Exception ex)
        {
            log.LogCritical(ex, "Fatal error.");
            return 1;
        }
    }

    private static void Validate(AppConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.OpcUa.EndpointUrl))
            throw new InvalidOperationException("OpcUa.EndpointUrl is required.");

        if (config.Tags.Count == 0)
            throw new InvalidOperationException("No tags configured (Tags[] is empty).");

        if (string.Equals(config.OpcUa.SecurityPolicy, "None", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine(
                "WARNING: SecurityPolicy=None — acceptable for LAB bring-up ONLY. " +
                "Use Basic256Sha256 + Sign/SignAndEncrypt in production (SEC-01).");
        }
    }
}
