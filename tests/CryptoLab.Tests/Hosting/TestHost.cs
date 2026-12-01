// Apoyo de las pruebas de T03: configuración válida, log capturado y un host ya escuchando.
using CryptoLab.Api;
using CryptoLab.Common;
using CryptoLab.Identity;
using CryptoLab.Web;
using Microsoft.Extensions.Logging;

namespace CryptoLab.Tests.Hosting;

internal sealed class CollectingLoggerProvider : ILoggerProvider
{
    public List<string> Messages { get; } = [];

    public ILogger CreateLogger(string categoryName) => new CollectingLogger(Messages);

    public void Dispose()
    {
    }

    private sealed class CollectingLogger(List<string> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var text = formatter(state, exception);
            if (exception is not null)
            {
                text = text + Environment.NewLine + exception;
            }

            lock (messages)
            {
                messages.Add(text);
            }
        }
    }
}

internal static class CryptoLabConfiguration
{
    public static Dictionary<string, string?> Valid(string? keysPath = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["CryptoLab:Profile"] = "Demo",
            ["CryptoLab:DailyLimitCents"] = "1000000",
            ["CryptoLab:ReauthenticationThresholdCents"] = "100000",
            ["CryptoLab:Balances:AnaCheckingCents"] = "1500000",
            ["CryptoLab:Balances:AnaSavingsCents"] = "500000",
            ["CryptoLab:Balances:BrunoCheckingCents"] = "80000",
            ["CryptoLab:Balances:BrunoSavingsCents"] = "20000",
            ["CryptoLab:Balances:CarlaCheckingCents"] = "10000",
            ["CryptoLab:Balances:CarlaSavingsCents"] = "100000",
            ["CryptoLab:Balances:DoraCheckingCents"] = "100000",
            ["CryptoLab:Balances:DoraSavingsCents"] = "0",
        };
        if (keysPath is not null)
        {
            values["CryptoLab:KeysPath"] = keysPath;
        }

        return values;
    }

    public static void Apply(WebApplicationBuilder builder, IReadOnlyDictionary<string, string?> values)
    {
        builder.Configuration.AddInMemoryCollection(values);
    }
}

internal static class StartedHost
{
    public static async Task<WebApplication> StartAsync(
        CryptoLabComponent component,
        CollectingLoggerProvider logs,
        string? keysPath,
        Action<Dictionary<string, string?>>? change = null)
    {
        var values = CryptoLabConfiguration.Valid(keysPath);
        change?.Invoke(values);
        var data = Path.Combine(Path.GetTempPath(), "cryptolab-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data);
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(data, "identity.db")}";

        WebApplication app = component switch
        {
            CryptoLabComponent.Identity => CryptoLabIdentityHost.Create([], Configure),
            CryptoLabComponent.Web => CryptoLabWebHost.Create([], Configure),
            CryptoLabComponent.Api => CryptoLabApiHost.Create([], Configure),
            _ => throw new ArgumentOutOfRangeException(nameof(component)),
        };
        await app.StartAsync();
        return app;

        void Configure(WebApplicationBuilder builder)
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Environment.EnvironmentName = Environments.Development;
            builder.Logging.AddProvider(logs);
            CryptoLabConfiguration.Apply(builder, values);
        }
    }
}
