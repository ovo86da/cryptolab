// Arranque: configuración incoherente, archivos de clave (T03) y la sesión del servidor de identidad (T04).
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

internal sealed class UnixTheoryAttribute : TheoryAttribute
{
    public UnixTheoryAttribute()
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
    public void Ensure_PerTransferLimitNotFiveThousand_RefusesAndLogsTheValue()
    {
        // RS-27 y RNF-13: el máximo a un tercero es USD 5.000. Con 1 centavo la API no
        // arranca y el log dice lo que llegó. La excepción no repite el monto.
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid();
        values["CryptoLab:PerTransferLimitCents"] = "1";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateApi(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        Assert.DoesNotContain("500000", exception.Message, StringComparison.Ordinal);
        Assert.Contains(logs.Messages, message => message.Contains("USD 5.000", StringComparison.Ordinal)
            && message.Contains("Llegó 1", StringComparison.Ordinal));
    }

    [Fact]
    public void Ensure_RecipientLookupsNotTenPerMinute_RefusesAndLogsTheValue()
    {
        // Pregunta 15 y RS-33: son 10 consultas por minuto. Con 100 se podría recorrer
        // titulares. No arranca y el log dice el 100. La excepción no lo repite.
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid();
        values["CryptoLab:RecipientLookupsPerMinute"] = "100";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateApi(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        Assert.DoesNotContain("100", exception.Message, StringComparison.Ordinal);
        Assert.Contains(logs.Messages, message => message.Contains("10 por minuto", StringComparison.Ordinal)
            && message.Contains("Llegó 100", StringComparison.Ordinal));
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
    public void Ensure_IdentitySessionDiffersFromDesign_RefusesAndLogsTheReason()
    {
        // RS-19: 9 horas en el servidor de identidad durarían más que la sesión de la web
        // (pregunta 7: 15 minutos y 8 horas). No se arranca.
        using var temp = new Tool.TempDirectory();
        LabKeySamples.Write(temp.Path, CryptoLabStartup.MasterKeyFileName, LabKeySamples.NewKey());
        LabKeySamples.Write(temp.Path, CryptoLabStartup.PepperKeyFileName, LabKeySamples.NewKey());
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid(temp.Path);
        values["CryptoLab:SessionAbsoluteHours"] = "9";
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(temp.Path, "identity.db")}";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateIdentity(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        Assert.Contains(logs.Messages, message => message.Contains("8 horas", StringComparison.Ordinal)
            && message.Contains('9'));
    }

    [Fact]
    public void Ensure_PasswordIterationsBelowOwasp_RefusesAndLogsTheValue()
    {
        // RS-02: 100.000 es el defecto de Identity y queda por debajo de OWASP.
        // El servidor de identidad no arranca y el log dice cuántas llegaron.
        AssertIdentityPasswordRefuses(
            values => values["CryptoLab:PasswordIterationCount"] = "100000",
            "Llegó 100000.");
    }

    [Fact]
    public void Ensure_PasswordMinLengthBelowRs01_RefusesAndLogsTheValue()
    {
        // RS-01, H-21: con 6, el defecto de Identity, se aceptarían contraseñas cortas.
        // El servidor de identidad no arranca y el log dice qué llegó.
        AssertIdentityPasswordRefuses(
            values => values["CryptoLab:PasswordMinLength"] = "6",
            "Llegó 6.");
    }

    [Fact]
    public void Ensure_PasswordMaxLengthOtherThanDesign_RefusesAndLogsTheValue()
    {
        // RS-01: el máximo de diseño es 128. Con 32 una frase larga no cabría (RS-01 pide al
        // menos 64). El servidor de identidad no arranca y el log dice qué llegó.
        AssertIdentityPasswordRefuses(
            values => values["CryptoLab:PasswordMaxLength"] = "32",
            "Llegó 32.");
    }

    [Fact]
    public void Ensure_LockoutFailureLimitBelowDesign_RefusesAndLogsTheValue()
    {
        // Pregunta 6: el bloqueo es a los 5 fallos. Con 3, no arranca y el log dice el 3.
        AssertIdentityPasswordRefuses(
            values => values["CryptoLab:LockoutFailureLimit"] = "3",
            "Llegó 3.");
    }

    [Fact]
    public void Ensure_ReauthenticationLifetimeNotTwoMinutes_RefusesAndLogsTheValue()
    {
        // RS-14: la reautenticación vence a los 2 minutos. Con 5, el servidor de identidad
        // no arranca y el log dice el 5. La excepción no lo repite.
        AssertIdentityPasswordRefuses(
            values => values["CryptoLab:ReauthenticationLifetimeMinutes"] = "5",
            "Llegó 5.");
    }

    [Fact]
    public void Ensure_ApiWithoutReauthenticationLifetime_RefusesAndLogsZero()
    {
        // RS-14: si el appsettings de la API no trae el plazo, el entero queda en 0 y
        // ningún auth_time pasa. No arranca y el log dice que llegó 0. Hay que quitar
        // el JSON: si no, el archivo ya trae 2 y la ausencia no se ve.
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid();
        values.Remove("CryptoLab:ReauthenticationLifetimeMinutes");
        values["ConnectionStrings:DefaultConnection"] =
            $"DataSource={Path.Combine(Path.GetTempPath(), "cryptolab-tests", Guid.NewGuid().ToString("N"), "api.db")}";

        var exception = Assert.Throws<InvalidOperationException>(() =>
            CryptoLabApiHost.Create([], builder =>
            {
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Logging.AddProvider(logs);
                builder.Configuration.Sources.Clear();
                CryptoLabConfiguration.Apply(builder, values);
            }));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        Assert.DoesNotContain('0', exception.Message);
        Assert.Contains(logs.Messages, message => message.Contains("2 minutos", StringComparison.Ordinal)
            && message.Contains("Llegó 0", StringComparison.Ordinal));
    }

    [Fact]
    public void Ensure_ApiReauthenticationLifetimeNotTwoMinutes_RefusesAndLogsTheValue()
    {
        // RS-14: con 5 minutos la API aceptaría un auth_time que ya venció. No arranca
        // y el log dice el 5. La excepción no lo repite.
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid();
        values["CryptoLab:ReauthenticationLifetimeMinutes"] = "5";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateApi(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        Assert.DoesNotContain('5', exception.Message);
        Assert.Contains(logs.Messages, message => message.Contains("2 minutos", StringComparison.Ordinal)
            && message.Contains("Llegó 5", StringComparison.Ordinal));
    }

    [Fact]
    public void Ensure_LockoutMinutesNotTheProgressiveScale_RefusesAndLogsTheValue()
    {
        // Pregunta 6: la escala es 1, 5, 15 y 60. Un solo valor de 5 minutos no arranca
        // y el log dice lo que llegó.
        AssertIdentityPasswordRefuses(values =>
        {
            values["CryptoLab:LockoutMinutes:0"] = "5";
            values.Remove("CryptoLab:LockoutMinutes:1");
            values.Remove("CryptoLab:LockoutMinutes:2");
            values.Remove("CryptoLab:LockoutMinutes:3");
        }, "Llegó 5.", replaceConfiguration: true);
    }

    [Fact]
    public void Ensure_ApiWithoutSessionSettings_Starts()
    {
        // La web y la API no leen la sesión ni el bloqueo de contraseñas. No deben exigir
        // esos valores: solo los usa el servidor de identidad (T04, T06).
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid();
        values.Remove("CryptoLab:SessionIdleMinutes");
        values.Remove("CryptoLab:SessionAbsoluteHours");
        values.Remove("CryptoLab:PasswordIterationCount");
        values.Remove("CryptoLab:LockoutFailureLimit");
        values.Remove("CryptoLab:LockoutMinutes:0");
        values.Remove("CryptoLab:LockoutMinutes:1");
        values.Remove("CryptoLab:LockoutMinutes:2");
        values.Remove("CryptoLab:LockoutMinutes:3");

        using var app = CreateApi(logs, values);

        Assert.Empty(logs.Errors);
        Assert.NotNull(app);
    }

    [Theory]
    [InlineData("Normal")]
    [InlineData("Demo")]
    public void Ensure_NormalOrDemoProfile_Starts(string profile)
    {
        // Profile acepta Normal o Demo. Los appsettings usan Demo. Un aviso de arranque
        // (por ejemplo el de Data Protection) no es un fallo: solo cuenta el nivel Error.
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid();
        values["CryptoLab:Profile"] = profile;

        using var app = CreateApi(logs, values);

        Assert.Empty(logs.Errors);
        Assert.NotNull(app);
    }

    [Fact]
    public void Ensure_ProfileIsNeitherNormalNorDemo_RefusesAndLogsTheProfile()
    {
        // Un perfil distinto de Normal o Demo no arranca (T03).
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid();
        values["CryptoLab:Profile"] = "Prod";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateWeb(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        Assert.Contains(logs.Messages, message => message.Contains("Prod", StringComparison.Ordinal)
            && message.Contains("Normal", StringComparison.Ordinal)
            && message.Contains("Demo", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(CryptoLabStartup.MasterKeyFileName)]
    [InlineData(CryptoLabStartup.PepperKeyFileName)]
    [InlineData(CryptoLabStartup.WebClientSecretFileName)]
    public void Ensure_MissingKeyFile_RefusesWithoutCreatingOneAndDoesNotLogTheMaterial(string missingName)
    {
        // US-22 ❌6 y RS-58: falta master.key, pepper.key o web-client.secret. No se genera
        // uno nuevo y el log nombra el archivo, no su contenido.
        using var temp = new Tool.TempDirectory();
        var material = LabKeySamples.NewKey();
        foreach (var name in new[]
        {
            CryptoLabStartup.MasterKeyFileName,
            CryptoLabStartup.PepperKeyFileName,
            CryptoLabStartup.WebClientSecretFileName,
        })
        {
            if (name != missingName)
            {
                LabKeySamples.Write(temp.Path, name, material);
            }
        }
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid(temp.Path);
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(temp.Path, "identity.db")}";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateIdentity(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        Assert.False(File.Exists(Path.Combine(temp.Path, missingName)));
        var log = string.Join('\n', logs.Messages);
        Assert.Contains(missingName, log, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToHexString(material), log, StringComparison.Ordinal);
        Assert.DoesNotContain(temp.Path, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no-es-una-clave-de-32-bytes")]
    public void Ensure_KeyFileDoesNotDecodeTo32Bytes_RefusesAndDoesNotLogTheContent(string contents)
    {
        // Un .key vacío o que no decodifica a 32 bytes no es una clave del laboratorio.
        // El log nombra el archivo y no el contenido (RS-35).
        using var temp = new Tool.TempDirectory();
        LabKeySamples.Write(temp.Path, CryptoLabStartup.MasterKeyFileName, LabKeySamples.NewKey());
        LabKeySamples.Write(temp.Path, CryptoLabStartup.WebClientSecretFileName, LabKeySamples.NewKey());
        var pepper = Path.Combine(temp.Path, CryptoLabStartup.PepperKeyFileName);
        File.WriteAllText(pepper, contents);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(pepper, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid(temp.Path);
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(temp.Path, "identity.db")}";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateIdentity(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        var log = string.Join('\n', logs.Messages);
        Assert.Contains(CryptoLabStartup.PepperKeyFileName, log, StringComparison.Ordinal);
        Assert.Contains("32 bytes", log, StringComparison.Ordinal);
        if (contents.Length > 0)
        {
            Assert.DoesNotContain(contents, log, StringComparison.Ordinal);
        }

        Assert.Equal(contents, File.ReadAllText(pepper));
    }

    [UnixTheory]
    [InlineData(CryptoLabStartup.PepperKeyFileName)]
    [InlineData(CryptoLabStartup.WebClientSecretFileName)]
    public void Ensure_KeyFileModeMoreOpenThan600_RefusesAndLogsTheMode(string openName)
    {
        // US-22 ❌11 y RS-58: un archivo de clave que otros usuarios de la máquina pueden leer
        // (más abierto que 600) no debe servir para arrancar. En Windows no se comprueba:
        // es la limitación documentada de RS-35.
        using var temp = new Tool.TempDirectory();
        var material = "material-ficticio-que-no-va-al-log";
        foreach (var name in new[]
        {
            CryptoLabStartup.MasterKeyFileName,
            CryptoLabStartup.PepperKeyFileName,
            CryptoLabStartup.WebClientSecretFileName,
        })
        {
            if (name == openName)
            {
                continue;
            }

            LabKeySamples.Write(temp.Path, name, LabKeySamples.NewKey());
        }

        var openPath = Path.Combine(temp.Path, openName);
        File.WriteAllText(openPath, material);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                openPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid(temp.Path);
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(temp.Path, "identity.db")}";

        var exception = Assert.Throws<InvalidOperationException>(() => CreateIdentity(logs, values));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        var log = string.Join('\n', logs.Messages);
        Assert.Contains(openName, log, StringComparison.Ordinal);
        Assert.Contains("644", log, StringComparison.Ordinal);
        Assert.DoesNotContain(material, log, StringComparison.Ordinal);
        Assert.Equal(material, File.ReadAllText(openPath));
    }

    [Fact]
    public void Ensure_OwnerOnlyKeys_LoadsThemWithoutLoggingTheMaterial()
    {
        // El camino válido del servidor de identidad: con 600 (o sin comprobar el modo en
        // Windows) carga las claves y el log no recibe el material (RS-35, RS-39).
        using var temp = new Tool.TempDirectory();
        var master = LabKeySamples.NewKey();
        var pepper = LabKeySamples.NewKey();
        LabKeySamples.Write(temp.Path, CryptoLabStartup.MasterKeyFileName, master);
        LabKeySamples.Write(temp.Path, CryptoLabStartup.PepperKeyFileName, pepper);
        var secret = LabKeySamples.NewKey();
        LabKeySamples.Write(temp.Path, CryptoLabStartup.WebClientSecretFileName, secret);
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid(temp.Path);
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(temp.Path, "identity.db")}";

        using var app = CreateIdentity(logs, values);
        var keys = app.Services.GetRequiredService<LabKeyHolder>().Current;

        Assert.NotNull(keys);
        Assert.Equal(master, keys.Master);
        Assert.Equal(pepper, keys.Pepper);
        var log = string.Join('\n', logs.Messages);
        Assert.DoesNotContain(Convert.ToHexString(master), log, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToHexString(pepper), log, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToHexString(secret), log, StringComparison.Ordinal);
        Assert.DoesNotContain(keys.WebClientSecret, log, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://localhost:7102")]
    [InlineData("https://localhost:7102/accounts")]
    [InlineData("https://atacante.test:7102?x=1")]
    public void Ensure_IdentityWebOriginNotHttpsOrigin_RefusesAndLogsTheValue(string origin)
    {
        // T18c: "Volver al banco" y "Cerrar sesión" del servidor de identidad salen de
        // CryptoLab:WebOrigin. Un valor vacío, en http o con ruta o consulta mandaría la
        // barra fuera del canal cifrado o a otra página. No arranca y el log dice el valor.
        AssertIdentityPasswordRefuses(
            values => values["CryptoLab:WebOrigin"] = origin,
            $"Llegó \"{origin}\".",
            replaceConfiguration: true);
    }

    private static void AssertIdentityPasswordRefuses(
        Action<Dictionary<string, string?>> change,
        string expected,
        bool replaceConfiguration = false)
    {
        using var temp = new Tool.TempDirectory();
        LabKeySamples.Write(temp.Path, CryptoLabStartup.MasterKeyFileName, LabKeySamples.NewKey());
        LabKeySamples.Write(temp.Path, CryptoLabStartup.PepperKeyFileName, LabKeySamples.NewKey());
        LabKeySamples.Write(temp.Path, CryptoLabStartup.WebClientSecretFileName, LabKeySamples.NewKey());
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid(temp.Path);
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(temp.Path, "identity.db")}";
        change(values);

        // El appsettings del proyecto deja [1, 5, 15, 60]. Para probar un arreglo más corto
        // hay que quitar esa fuente: una clave en memoria no borra los índices que ya trae el JSON.
        var exception = Assert.Throws<InvalidOperationException>(() =>
            CryptoLabIdentityHost.Create([], builder =>
            {
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Logging.AddProvider(logs);
                builder.UseComponentSettings(CryptoLabComponent.Identity);
                if (replaceConfiguration)
                {
                    builder.Configuration.Sources.Clear();
                }

                CryptoLabConfiguration.Apply(builder, values);
            }));

        Assert.Equal(CryptoLabStartup.RefusedMessage, exception.Message);
        Assert.DoesNotContain(expected, exception.Message, StringComparison.Ordinal);
        Assert.Contains(logs.Messages, message => message.Contains(expected, StringComparison.Ordinal));
    }

    private static WebApplication CreateApi(CollectingLoggerProvider logs, Dictionary<string, string?> values)
    {
        // El appsettings de la API apunta a ../../data/api.db, relativo a la carpeta
        // de trabajo. Cada prueba usa su propia base para no compartir estado.
        if (!values.ContainsKey("ConnectionStrings:DefaultConnection"))
        {
            values["ConnectionStrings:DefaultConnection"] =
                $"DataSource={Path.Combine(Path.GetTempPath(), "cryptolab-tests", Guid.NewGuid().ToString("N"), "api.db")}";
        }

        return CryptoLabApiHost.Create([], builder => Configure(builder, CryptoLabComponent.Api, logs, values));
    }

    private static WebApplication CreateWeb(CollectingLoggerProvider logs, Dictionary<string, string?> values) =>
        CryptoLabWebHost.Create([], builder => Configure(builder, CryptoLabComponent.Web, logs, values));

    private static WebApplication CreateIdentity(CollectingLoggerProvider logs, Dictionary<string, string?> values) =>
        CryptoLabIdentityHost.Create([], builder => Configure(builder, CryptoLabComponent.Identity, logs, values));

    private static void Configure(
        WebApplicationBuilder builder,
        CryptoLabComponent component,
        CollectingLoggerProvider logs,
        Dictionary<string, string?> values)
    {
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.UseComponentSettings(component);
        builder.Logging.AddProvider(logs);
        CryptoLabConfiguration.Apply(builder, values);
    }
}
