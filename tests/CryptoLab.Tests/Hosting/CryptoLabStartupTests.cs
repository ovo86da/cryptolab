// Arranque: configuración incoherente y archivos de clave (T03).
using CryptoLab.Api;
using CryptoLab.Common;
using CryptoLab.Identity;
using CryptoLab.Web;
using Microsoft.Extensions.Logging;

namespace CryptoLab.Tests.Hosting;

/// <summary>La prueba corre en macOS y Linux. En Windows RS-35 no comprueba el modo del archivo.</summary>
internal sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "RS-35: en Windows no se comprueban los permisos del .key.";
        }
    }
}

public class CryptoLabStartupTests
{
    [Fact]
    public void Ensure_DailyLimitNotAboveThreshold_RefusesAndLogsTheReason()
    {
        // US-21 ❌4: alguien baja el límite diario por debajo del umbral (o los deja iguales)
        // para saltarse la reautenticación de la demostración de USD 2.000. El proceso no
        // escucha y el log del operador dice por qué; la excepción no repite los montos.
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid();
        values["CryptoLab:DailyLimitCents"] = "100000";
        values["CryptoLab:ReauthenticationThresholdCents"] = "100000";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateApi(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        Assert.Contains(logs.Messages, message => message.Contains("límite diario", StringComparison.Ordinal)
            && message.Contains("100000", StringComparison.Ordinal));
    }

    [Fact]
    public void Ensure_AnaCheckingBelowDemoTransfer_RefusesAndLogsTheReason()
    {
        // US-21 ❌4: los saldos de la configuración no alcanzan para transferir USD 2.000
        // en la demostración. No se arranca y el log lo explica.
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid();
        values["CryptoLab:Balances:AnaCheckingCents"] = "100";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateApi(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        Assert.Contains(logs.Messages, message => message.Contains("USD 2.000", StringComparison.Ordinal)
            && message.Contains("100", StringComparison.Ordinal));
    }

    [Fact]
    public void Ensure_ProfileIsNotDemo_RefusesAndLogsTheProfile()
    {
        // El perfil distinto de Demo también es configuración con la que no se arranca (T03).
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid();
        values["CryptoLab:Profile"] = "Prod";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateWeb(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        Assert.Contains(logs.Messages, message => message.Contains("Prod", StringComparison.Ordinal)
            && message.Contains("Demo", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(CryptoLabStartup.MasterKeyFileName)]
    [InlineData(CryptoLabStartup.PepperKeyFileName)]
    public void Ensure_MissingKeyFile_RefusesWithoutCreatingOneAndDoesNotLogTheMaterial(string missingName)
    {
        // US-22 ❌6: falta master.key o pepper.key. No se genera una clave nueva (eso dejaría
        // ilegibles las semillas y los hashes) y el log nombra el archivo, no su contenido.
        using var temp = new Tool.TempDirectory();
        var presentName = missingName == CryptoLabStartup.MasterKeyFileName
            ? CryptoLabStartup.PepperKeyFileName
            : CryptoLabStartup.MasterKeyFileName;
        var material = "material-ficticio-que-no-va-al-log";
        WriteKey(Path.Combine(temp.Path, presentName), material, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid(temp.Path);
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(temp.Path, "identity.db")}";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateIdentity(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        Assert.False(File.Exists(Path.Combine(temp.Path, missingName)));
        var log = string.Join('\n', logs.Messages);
        Assert.Contains(missingName, log, StringComparison.Ordinal);
        Assert.DoesNotContain(material, log, StringComparison.Ordinal);
        Assert.DoesNotContain(temp.Path, exception.Message, StringComparison.Ordinal);
    }

    [UnixFact]
    public void Ensure_KeyFileModeMoreOpenThan600_RefusesAndLogsTheMode()
    {
        // US-22 ❌11: un .key que otros usuarios de la máquina pueden leer (más abierto que
        // 600) no debe servir para arrancar. En Windows no se comprueba: es la limitación
        // documentada de RS-35.
        using var temp = new Tool.TempDirectory();
        var material = "material-ficticio-que-no-va-al-log";
        WriteKey(Path.Combine(temp.Path, CryptoLabStartup.MasterKeyFileName), material, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var pepper = Path.Combine(temp.Path, CryptoLabStartup.PepperKeyFileName);
        WriteKey(
            pepper,
            material,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid(temp.Path);
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(temp.Path, "identity.db")}";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateIdentity(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        var log = string.Join('\n', logs.Messages);
        Assert.Contains(CryptoLabStartup.PepperKeyFileName, log, StringComparison.Ordinal);
        Assert.Contains("644", log, StringComparison.Ordinal);
        Assert.DoesNotContain(material, log, StringComparison.Ordinal);
        Assert.Equal(material, File.ReadAllText(pepper));
    }

    [Fact]
    public void Ensure_OwnerOnlyKeys_LoadsThemWithoutLoggingTheMaterial()
    {
        // El camino válido del servidor de identidad: con 600 (o sin comprobar el modo en
        // Windows) carga las claves y el log no recibe el material (RS-35, RS-39).
        using var temp = new Tool.TempDirectory();
        var master = "clave-maestra-ficticia";
        var pepper = "pepper-ficticio";
        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        WriteKey(Path.Combine(temp.Path, CryptoLabStartup.MasterKeyFileName), master, mode);
        WriteKey(Path.Combine(temp.Path, CryptoLabStartup.PepperKeyFileName), pepper, mode);
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid(temp.Path);
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(temp.Path, "identity.db")}";

        using var app = CreateIdentity(logs, values);
        var keys = app.Services.GetRequiredService<LabKeyHolder>().Current;

        Assert.NotNull(keys);
        Assert.Equal(master, System.Text.Encoding.UTF8.GetString(keys.Master));
        Assert.Equal(pepper, System.Text.Encoding.UTF8.GetString(keys.Pepper));
        var log = string.Join('\n', logs.Messages);
        Assert.DoesNotContain(master, log, StringComparison.Ordinal);
        Assert.DoesNotContain(pepper, log, StringComparison.Ordinal);
    }

    private static WebApplication CreateApi(CollectingLoggerProvider logs, Dictionary<string, string?> values) =>
        CryptoLabApiHost.Create([], builder => Configure(builder, logs, values));

    private static WebApplication CreateWeb(CollectingLoggerProvider logs, Dictionary<string, string?> values) =>
        CryptoLabWebHost.Create([], builder => Configure(builder, logs, values));

    private static WebApplication CreateIdentity(CollectingLoggerProvider logs, Dictionary<string, string?> values) =>
        CryptoLabIdentityHost.Create([], builder => Configure(builder, logs, values));

    private static void Configure(
        WebApplicationBuilder builder,
        CollectingLoggerProvider logs,
        Dictionary<string, string?> values)
    {
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddProvider(logs);
        CryptoLabConfiguration.Apply(builder, values);
    }

    private static void WriteKey(string path, string contents, UnixFileMode mode)
    {
        File.WriteAllText(path, contents);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, mode);
        }
    }
}
