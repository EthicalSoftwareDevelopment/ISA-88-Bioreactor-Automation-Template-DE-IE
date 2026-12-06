using Bioreactor.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BioreactorOpcUaClient;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
            .AddEnvironmentVariables()
            .Build();

        var appConfig = configuration.Get<AppConfig>() ?? new AppConfig();
        Validate(appConfig);

        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            builder.AddSimpleConsole(options =>
            {
                options.SingleLine = true;
                options.TimestampFormat = "HH:mm:ss ";
            });
            builder.SetMinimumLevel(LogLevel.Information);
        });

        // --- DI composition root: swap point between the real backend and the demo simulation ---
        services.AddSingleton(appConfig);
        services.AddSingleton(appConfig.Database);
        services.AddSingleton(appConfig.Historian);
        services.AddSingleton(appConfig.Redis);
        services.AddSingleton<IActivationGate, ActivationGate>();

        // Historian: SQLite (dev) or QuestDB (prod), wrapped in a store-and-forward buffer.
        services.AddSingleton<SqliteHistoryStore>();
        services.AddSingleton<QuestDbHistorian>();
        services.AddSingleton<IHistorian>(sp =>
        {
            var h = appConfig.Historian;
            IHistorian primary = h.Type.Equals("questdb", StringComparison.OrdinalIgnoreCase)
                ? sp.GetRequiredService<QuestDbHistorian>()
                : sp.GetRequiredService<SqliteHistoryStore>();
            return new BufferedHistorian(primary, h, sp.GetRequiredService<ILogger<BufferedHistorian>>());
        });

        services.AddSingleton<ILiveStateStore, RedisLiveStateStore>();   // Redis shared state
        services.AddSingleton<ILeaderElection, RedisLeaderElection>();   // active/standby collectors
        services.AddSingleton<ICommandSink, CommandConsumer>();          // operator commands (HMI -> Redis -> PLC)
        services.AddSingleton<OpcUaClientService>();      // real CODESYS OPC UA source
        services.AddSingleton<SimulatedClientService>();  // demo / simulation source
        services.AddSingleton<IBioreactorClient, FallbackBioreactorClient>();
        services.AddSingleton<Runner>();

        await using var provider = services.BuildServiceProvider();
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

        try
        {
            return await provider.GetRequiredService<Runner>().RunAsync(cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Fatal error.");
            return 1;
        }
    }

    private static void Validate(AppConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.OpcUa.EndpointUrl))
            throw new InvalidOperationException("OpcUa.EndpointUrl is required.");

        if (config.Tags.Count == 0)
            throw new InvalidOperationException("No tags configured (Tags[] is empty).");

        if (!config.OpcUa.DemoMode && string.Equals(config.OpcUa.SecurityPolicy, "None", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine(
                "WARNING: SecurityPolicy=None - acceptable for LAB bring-up ONLY. " +
                "Use Basic256Sha256 + Sign/SignAndEncrypt in production (SEC-01).");
        }
    }
}
