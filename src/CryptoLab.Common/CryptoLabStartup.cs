// Comprueba la configuración y los .key antes de que el proceso escuche (RNF-13, RS-35, T03).
using System.Buffers.Text;
using Microsoft.Extensions.Logging;

namespace CryptoLab.Common;

/// <summary>Resultado de negar el arranque: el detalle va al log y la excepción no lo repite.</summary>
public static class CryptoLabStartup
{
    /// <summary>
    /// Mensaje que ve quien ejecuta el proceso. No nombra archivos, permisos ni montos:
    /// eso queda en el log del operador (US-21 ❌4, US-22 ❌6 y ❌11, RS-56).
    /// </summary>
    public const string RefusedMessage = "CryptoLab no arrancó. El detalle está en el log del operador.";

    /// <summary>Nombre de <c>master.key</c> (RS-35).</summary>
    public const string MasterKeyFileName = "master.key";

    /// <summary>Nombre de <c>pepper.key</c> (RS-35).</summary>
    public const string PepperKeyFileName = "pepper.key";

    /// <summary>
    /// Secreto del cliente confidencial de la web. Lo crea <c>keys init</c>, igual que los
    /// <c>.key</c>, y no va en Git (RS-58).
    /// </summary>
    public const string WebClientSecretFileName = "web-client.secret";

    /// <summary>
    /// Tamaño de cada clave, el mismo que escribe <c>keys init</c>: 32 bytes en base64url (AES-256, T02).
    /// </summary>
    public const int KeySizeBytes = 32;

    /// <summary>
    /// Solo el dueño lee y escribe. En macOS y Linux un modo con cualquier otro bit
    /// (grupo u otros) es más abierto que <c>600</c> y el proceso no arranca (RS-35).
    /// </summary>
    public const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// Revisa el perfil, el límite, los saldos, el plazo de reautenticación de la API
    /// y, en el servidor de identidad, la sesión, las contraseñas y los <c>.key</c>.
    /// </summary>
    /// <remarks>
    /// Si algo no cumple, escribe cada motivo en el log y lanza <see cref="InvalidOperationException"/>
    /// con <see cref="RefusedMessage"/>. No crea un <c>.key</c> que falte (RS-35).
    /// </remarks>
    public static LabKeys? Ensure(CryptoLabOptions options, CryptoLabComponent component, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        var errors = new List<string>();
        CollectConfigurationErrors(options, errors);
        LabKeys? keys = null;
        if (component == CryptoLabComponent.Identity)
        {
            CollectIdentitySessionErrors(options, errors);
            CollectIdentityPasswordErrors(options, errors);
            CollectWebOriginErrors(options, errors);
            keys = ReadKeys(options, errors);
        }

        if (component == CryptoLabComponent.Web)
        {
            CollectWebSessionErrors(options, errors);
        }

        // La web no lee este plazo. La API sí: sin él el entero queda en 0 y rechaza
        // cualquier auth_time (RS-14, T15).
        if (component is CryptoLabComponent.Identity or CryptoLabComponent.Api)
        {
            CollectReauthenticationErrors(options, errors);
        }

        if (errors.Count == 0)
        {
            return keys;
        }

        foreach (var error in errors)
        {
            logger.LogError("{StartupError}", error);
        }

        throw new InvalidOperationException(RefusedMessage);
    }

    /// <summary>Carpeta de claves por defecto, la misma que usa <c>keys init</c> (RS-35).</summary>
    public static string DefaultKeysPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cryptolab", "keys");

    private static void CollectIdentitySessionErrors(CryptoLabOptions options, List<string> errors)
    {
        // Cualquier otro par dejaría la sesión del servidor de identidad distinta de la de la web.
        // Los dos perfiles usan los mismos números (pregunta 7, RS-19).
        if (options.SessionIdleMinutes != CryptoLabOptions.DesignSessionIdleMinutes
            || options.SessionAbsoluteHours != CryptoLabOptions.DesignSessionAbsoluteHours)
        {
            errors.Add(
                $"La sesión del servidor de identidad debe ser {CryptoLabOptions.DesignSessionIdleMinutes} minutos de inactividad y {CryptoLabOptions.DesignSessionAbsoluteHours} horas de tope. Llegó {options.SessionIdleMinutes} minutos y {options.SessionAbsoluteHours} horas.");
        }
    }

    private static void CollectWebOriginErrors(CryptoLabOptions options, List<string> errors)
    {
        // Solo un origen https, sin ruta ni consulta: la barra le agrega la ruta. Un valor
        // http o con otra forma llevaría la sesión fuera del canal cifrado (RS-21, T18c).
        if (!Uri.TryCreate(options.WebOrigin, UriKind.Absolute, out var origin)
            || origin.Scheme != Uri.UriSchemeHttps
            || origin.AbsolutePath != "/"
            || origin.Query.Length > 0
            || origin.Fragment.Length > 0
            || !string.IsNullOrEmpty(origin.UserInfo))
        {
            errors.Add($"CryptoLab:WebOrigin debe ser un origen https sin ruta, por ejemplo https://localhost:7102. Llegó \"{options.WebOrigin}\".");
        }
    }

    private static void CollectWebSessionErrors(CryptoLabOptions options, List<string> errors)
    {
        // El mismo par que el servidor de identidad. Si la web durara más, el refresh
        // token o una cookie vieja alargarían la sesión que RS-19 ya dio por terminada.
        if (options.SessionIdleMinutes != CryptoLabOptions.DesignSessionIdleMinutes
            || options.SessionAbsoluteHours != CryptoLabOptions.DesignSessionAbsoluteHours)
        {
            errors.Add(
                $"La sesión de la web debe ser {CryptoLabOptions.DesignSessionIdleMinutes} minutos de inactividad y {CryptoLabOptions.DesignSessionAbsoluteHours} horas de tope. Llegó {options.SessionIdleMinutes} minutos y {options.SessionAbsoluteHours} horas.");
        }
    }

    /// <summary>
    /// Lee <c>web-client.secret</c> para la web. Es el mismo archivo que registra el
    /// servidor de identidad; la web no necesita <c>master.key</c> ni <c>pepper.key</c> (RS-58).
    /// </summary>
    public static string ReadWebClientSecret(CryptoLabOptions options, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        var errors = new List<string>();
        var directory = string.IsNullOrWhiteSpace(options.KeysPath) ? DefaultKeysPath() : options.KeysPath;
        var path = Path.Combine(directory, WebClientSecretFileName);
        if (TryReadSecret(path, errors, out var secret))
        {
            return secret;
        }

        foreach (var error in errors)
        {
            logger.LogError("{StartupError}", error);
        }

        throw new InvalidOperationException(RefusedMessage);
    }

    private static void CollectIdentityPasswordErrors(CryptoLabOptions options, List<string> errors)
    {
        // La web y la API no hashean contraseñas. Un valor distinto dejaría los hashes
        // por debajo de OWASP o un bloqueo fijo fácil de esperar (RS-02, RS-04, pregunta 6).
        if (options.PasswordIterationCount != CryptoLabOptions.DesignPasswordIterationCount)
        {
            errors.Add(
                $"El hash de contraseñas debe usar {CryptoLabOptions.DesignPasswordIterationCount} iteraciones de PBKDF2 (OWASP, RS-02). Llegó {options.PasswordIterationCount}.");
        }

        // Un mínimo menor aceptaría las contraseñas cortas que RS-01 prohíbe; si el valor
        // falta, llega 0 y no habría mínimo (H-21).
        if (options.PasswordMinLength != CryptoLabOptions.DesignPasswordMinLength)
        {
            errors.Add(
                $"La contraseña debe tener al menos {CryptoLabOptions.DesignPasswordMinLength} caracteres (RS-01). Llegó {options.PasswordMinLength}.");
        }

        if (options.PasswordMaxLength != CryptoLabOptions.DesignPasswordMaxLength)
        {
            errors.Add(
                $"El largo máximo de la contraseña debe ser {CryptoLabOptions.DesignPasswordMaxLength} caracteres (RS-01). Llegó {options.PasswordMaxLength}.");
        }

        if (options.LockoutFailureLimit != CryptoLabOptions.DesignLockoutFailureLimit)
        {
            errors.Add(
                $"El bloqueo debe ocurrir a los {CryptoLabOptions.DesignLockoutFailureLimit} fallos (pregunta 6, RS-04). Llegó {options.LockoutFailureLimit}.");
        }

        if (!options.LockoutMinutes.SequenceEqual(CryptoLabOptions.DesignLockoutMinutes))
        {
            var got = options.LockoutMinutes.Length == 0
                ? "ninguna"
                : string.Join(", ", options.LockoutMinutes);
            errors.Add(
                $"La duración del bloqueo debe ser {string.Join(", ", CryptoLabOptions.DesignLockoutMinutes)} minutos (pregunta 6, RS-04). Llegó {got}.");
        }
    }

    private static void CollectReauthenticationErrors(CryptoLabOptions options, List<string> errors)
    {
        // Lo leen el servidor de identidad y la API. Un valor mayor dejaría viva una
        // reautenticación que RS-14 ya da por vencida. Si falta, llega 0 y la API
        // no acepta ningún auth_time.
        if (options.ReauthenticationLifetimeMinutes != CryptoLabOptions.DesignReauthenticationLifetimeMinutes)
        {
            errors.Add(
                $"La reautenticación debe vencer a los {CryptoLabOptions.DesignReauthenticationLifetimeMinutes} minutos (RS-14). Llegó {options.ReauthenticationLifetimeMinutes}.");
        }
    }

    private static void CollectConfigurationErrors(CryptoLabOptions options, List<string> errors)
    {
        if (options.Profile is not ("Normal" or "Demo"))
        {
            var profile = options.Profile.Replace("\r", "").Replace("\n", "");
            errors.Add($"El perfil '{profile}' no es válido: CryptoLab solo arranca con Profile = Normal o Demo.");
        }

        // El límite diario tiene que dejar margen por encima del umbral: si cupiera una
        // transferencia que ya obliga a reautenticarse y el diario la rechazara antes,
        // la demostración de USD 2.000 no se podría hacer (RNF-13, RS-27, RF-29).
        if (options.DailyLimitCents <= options.ReauthenticationThresholdCents)
        {
            errors.Add(
                $"El límite diario ({options.DailyLimitCents} centavos) no es mayor que el umbral de reautenticación ({options.ReauthenticationThresholdCents} centavos).");
        }

        // RS-27 fija USD 5.000. Otro valor cambiaría qué transferencia se rechaza por operación
        // y cuál llega al diario (RNF-13).
        if (options.PerTransferLimitCents != CryptoLabOptions.DesignPerTransferLimitCents)
        {
            errors.Add(
                $"El máximo por transferencia a un tercero debe ser {CryptoLabOptions.DesignPerTransferLimitCents} centavos, USD 5.000 (RS-27). Llegó {options.PerTransferLimitCents}.");
        }

        // Pregunta 15: 10 por minuto. Un número mayor dejaría recorrer titulares (RS-33, RNF-13).
        if (options.RecipientLookupsPerMinute != CryptoLabOptions.DesignRecipientLookupsPerMinute)
        {
            errors.Add(
                $"Las consultas del titular deben ser {CryptoLabOptions.DesignRecipientLookupsPerMinute} por minuto (pregunta 15, RS-33). Llegó {options.RecipientLookupsPerMinute}.");
        }

        var balances = options.Balances;
        if (balances.AnaCheckingCents < CryptoLabOptions.DemoTransferCents)
        {
            // La demostración transfiere USD 2.000 desde la corriente de ana (RNF-13).
            errors.Add(
                $"Los saldos no alcanzan para la demostración de USD 2.000: la corriente de ana tiene {balances.AnaCheckingCents} centavos y hacen falta al menos {CryptoLabOptions.DemoTransferCents}.");
        }

        if (balances.AnaSavingsCents < 0
            || balances.BrunoCheckingCents < 0
            || balances.BrunoSavingsCents < 0
            || balances.CarlaCheckingCents < 0
            || balances.CarlaSavingsCents < 0
            || balances.DoraCheckingCents < 0
            || balances.DoraSavingsCents < 0)
        {
            errors.Add("Hay un saldo de la demostración negativo. Los saldos de RF-24 no pueden ser negativos.");
        }
    }

    private static LabKeys? ReadKeys(CryptoLabOptions options, List<string> errors)
    {
        var directory = string.IsNullOrWhiteSpace(options.KeysPath) ? DefaultKeysPath() : options.KeysPath;
        var masterPath = Path.Combine(directory, MasterKeyFileName);
        var pepperPath = Path.Combine(directory, PepperKeyFileName);
        var secretPath = Path.Combine(directory, WebClientSecretFileName);
        var masterOk = TryReadKey(masterPath, errors, out var master);
        var pepperOk = TryReadKey(pepperPath, errors, out var pepper);
        var secretOk = TryReadSecret(secretPath, errors, out var secret);
        if (!masterOk || !pepperOk || !secretOk)
        {
            return null;
        }

        return new LabKeys(master, pepper, secret);
    }

    /// <summary>
    /// El secreto del cliente es el texto del archivo (base64url de 32 bytes). OpenIddict
    /// hashea ese texto; la web lee el mismo archivo, así que no se reescribe (RS-58).
    /// </summary>
    private static bool TryReadSecret(string path, List<string> errors, out string secret)
    {
        secret = "";
        if (!TryReadKey(path, errors, out _))
        {
            return false;
        }

        secret = File.ReadAllText(path).Trim();
        return true;
    }

    private static bool TryReadKey(string path, List<string> errors, out byte[] key)
    {
        key = [];
        if (!File.Exists(path))
        {
            // No se crea el archivo: una clave nueva dejaría ilegibles las semillas y los
            // hashes cifrados con la anterior, y el fallo pasaría desapercibido (RS-35).
            errors.Add($"Falta el archivo de clave {path}. No se generó una clave nueva.");
            return false;
        }

        if (!OperatingSystem.IsWindows() && IsMoreOpenThanOwnerReadWrite(File.GetUnixFileMode(path)))
        {
            var mode = FormatMode(File.GetUnixFileMode(path));
            errors.Add($"El archivo de clave {path} tiene permisos {mode}; se exige 600 (solo el dueño).");
            return false;
        }

        // El texto del archivo no entra en el mensaje: el log solo nombra la ruta (RS-35, RS-39).
        var encoded = File.ReadAllText(path).Trim();
        var buffer = new byte[KeySizeBytes];
        if (!Base64Url.TryDecodeFromChars(encoded, buffer, out var written) || written != KeySizeBytes)
        {
            errors.Add($"El archivo de clave {path} no contiene 32 bytes. No se generó una clave nueva.");
            return false;
        }

        key = buffer;
        return true;
    }

    private static bool IsMoreOpenThanOwnerReadWrite(UnixFileMode mode)
    {
        const UnixFileMode permissionBits = (UnixFileMode)0x1FF;
        return (mode & permissionBits & ~OwnerReadWrite) != 0;
    }

    private static string FormatMode(UnixFileMode mode) =>
        Convert.ToString((int)mode & 0x1FF, 8).PadLeft(3, '0');
}
