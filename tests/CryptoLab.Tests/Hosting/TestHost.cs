// Apoyo de las pruebas de arranque (T03) y de la sesión del servidor de identidad (T04).
using System.Buffers.Text;
using CryptoLab.Api;
using CryptoLab.Common;
using CryptoLab.Identity;
using CryptoLab.Web;
using Microsoft.Extensions.Logging;

namespace CryptoLab.Tests.Hosting;

internal sealed class CollectingLoggerProvider : ILoggerProvider
{
    private readonly List<LogEntry> entries = [];

    public IEnumerable<string> Messages => entries.Select(entry => entry.Text);

    /// <summary>Mensajes de nivel Error o superior. Un aviso de arranque no cuenta como fallo.</summary>
    public IEnumerable<string> Errors =>
        entries.Where(entry => entry.Level >= LogLevel.Error).Select(entry => entry.Text);

    public ILogger CreateLogger(string categoryName) => new CollectingLogger(entries);

    public void Dispose()
    {
    }

    private readonly record struct LogEntry(LogLevel Level, string Text);

    private sealed class CollectingLogger(List<LogEntry> entries) : ILogger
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

            lock (entries)
            {
                entries.Add(new LogEntry(logLevel, text));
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
            ["CryptoLab:SessionIdleMinutes"] = "15",
            ["CryptoLab:SessionAbsoluteHours"] = "8",
            ["CryptoLab:PasswordIterationCount"] = "220000",
            ["CryptoLab:PasswordMinLength"] = "12",
            ["CryptoLab:PasswordMaxLength"] = "128",
            ["CryptoLab:LockoutFailureLimit"] = "5",
            ["CryptoLab:LockoutMinutes:0"] = "1",
            ["CryptoLab:LockoutMinutes:1"] = "5",
            ["CryptoLab:LockoutMinutes:2"] = "15",
            ["CryptoLab:LockoutMinutes:3"] = "60",
            ["CryptoLab:DailyLimitCents"] = "1000000",
            ["CryptoLab:PerTransferLimitCents"] = "500000",
            ["CryptoLab:ReauthenticationThresholdCents"] = "100000",
            ["CryptoLab:RecipientLookupsPerMinute"] = "10",
            ["CryptoLab:ReauthenticationLifetimeMinutes"] = "2",
            ["CryptoLab:WebOrigin"] = "https://localhost:7102",
            ["CryptoLab:Balances:AnaCheckingCents"] = "1500000",
            ["CryptoLab:Balances:AnaSavingsCents"] = "500000",
            ["CryptoLab:Balances:BrunoCheckingCents"] = "80000",
            ["CryptoLab:Balances:BrunoSavingsCents"] = "20000",
            ["CryptoLab:Balances:CarlaCheckingCents"] = "10000",
            ["CryptoLab:Balances:CarlaSavingsCents"] = "100000",
            ["CryptoLab:Balances:DoraCheckingCents"] = "100000",
            ["CryptoLab:Balances:DoraSavingsCents"] = "0",
            // Las pruebas arrancan en Development y crean a ana. El seed de T12 solo corre
            // si esto está en true, como en appsettings.Development.json del proceso real.
            ["CryptoLab:LoadDevelopmentSeed"] = "false",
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

/// <summary>Escribe un .key de 32 bytes como lo hace <c>keys init</c>.</summary>
internal static class LabKeySamples
{
    public static byte[] NewKey()
    {
        var key = new byte[CryptoLabStartup.KeySizeBytes];
        System.Security.Cryptography.RandomNumberGenerator.Fill(key);
        return key;
    }

    public static void Write(string directory, string name, byte[] key)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, Base64Url.EncodeToString(key));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}

/// <summary>Host de prueba que borra su carpeta temporal al cerrarse.</summary>
internal sealed class RunningHost : IAsyncDisposable
{
    public RunningHost(WebApplication app, string dataDirectory)
    {
        App = app;
        DataDirectory = dataDirectory;
    }

    public WebApplication App { get; }

    public string DataDirectory { get; }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        if (Directory.Exists(DataDirectory))
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
    }
}

internal static class StartedHost
{
    public static async Task<RunningHost> StartAsync(
        CryptoLabComponent component,
        CollectingLoggerProvider logs,
        string? keysPath,
        Action<Dictionary<string, string?>>? change = null,
        Action<WebApplication>? map = null)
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
        map?.Invoke(app);
        await app.StartAsync();
        return new RunningHost(app, data);

        void Configure(WebApplicationBuilder builder)
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Environment.EnvironmentName = Environments.Development;
            builder.UseComponentSettings(component);
            builder.Logging.AddProvider(logs);
            CryptoLabConfiguration.Apply(builder, values);
        }
    }
}
