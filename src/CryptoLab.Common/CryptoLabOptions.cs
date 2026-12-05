// Configuración que los tres componentes validan antes de escuchar (RNF-13, T03).
namespace CryptoLab.Common;

/// <summary>Sección <c>CryptoLab</c> de la configuración.</summary>
/// <remarks>
/// Los montos van en centavos (RS-26). Los valores de partida viven en la configuración,
/// no en el código: límite diario USD 10.000 (RS-27), umbral USD 1.000 (RF-29) y los
/// saldos de RF-24. RNF-13 exige rechazar el arranque si el límite no supera al umbral
/// o si los saldos no alcanzan para la demostración de USD 2.000.
/// </remarks>
public sealed class CryptoLabOptions
{
    /// <summary>Nombre de la sección en appsettings.</summary>
    public const string SectionName = "CryptoLab";

    /// <summary>
    /// USD 2.000 en centavos. La demostración transfiere ese monto y, al superar el
    /// umbral de RF-29, pide reautenticación (RNF-13). No es un valor de configuración:
    /// si lo fuera, se podría bajar el mínimo y la comprobación no serviría.
    /// </summary>
    public const long DemoTransferCents = 200_000;

    /// <summary>Perfil de ejecución. Solo arranca con <c>Normal</c> o <c>Demo</c>. Los appsettings usan <c>Demo</c>.</summary>
    public string Profile { get; set; } = "";

    /// <summary>
    /// Inactividad de la sesión, en minutos. Pregunta 7 y RS-19: 15, en los dos perfiles.
    /// Lo leen el servidor de identidad (T04) y la web (T17).
    /// </summary>
    public const int DesignSessionIdleMinutes = 15;

    /// <summary>
    /// Tope de la sesión desde <c>auth_time</c>, en horas. Pregunta 7 y RS-19: 8.
    /// No puede alargarse: si no, la sesión del servidor de identidad duraría más que la de la web.
    /// </summary>
    public const int DesignSessionAbsoluteHours = 8;

    /// <summary>
    /// Minutos de inactividad, con expiración deslizante. Tiene que ser
    /// <see cref="DesignSessionIdleMinutes"/>. Lo usa el servidor de identidad (T04).
    /// </summary>
    public int SessionIdleMinutes { get; set; }

    /// <summary>
    /// Horas de tope desde <c>auth_time</c>. Tiene que ser <see cref="DesignSessionAbsoluteHours"/>.
    /// Lo usan el servidor de identidad (T04) y la web (T17).
    /// </summary>
    public int SessionAbsoluteHours { get; set; }

    /// <summary>
    /// Iteraciones de PBKDF2-HMAC-SHA512. RS-02: 220.000, el valor de OWASP.
    /// Identity trae 100.000 y deja el hash por debajo de ese valor.
    /// </summary>
    public const int DesignPasswordIterationCount = 220_000;

    /// <summary>
    /// Fallos que bloquean la cuenta. Pregunta 6 y RS-04: 5, en los dos perfiles.
    /// </summary>
    public const int DesignLockoutFailureLimit = 5;

    /// <summary>
    /// Largo mínimo de una contraseña, en caracteres Unicode. RS-01: 12 (requisitos 1.4,
    /// NIST SP 800-63B-4 y OWASP ASVS 5.0 V6.2.1). Identity trae 6.
    /// </summary>
    public const int DesignPasswordMinLength = 12;

    /// <summary>
    /// Largo máximo de una contraseña. RS-01 pide un máximo de al menos 64 (ASVS 5.0
    /// V6.2.9, NIST SP 800-63B-4). El diseño de S04 fija 128: deja frases largas y pone un
    /// tope al texto que llega a PBKDF2 en cada intento.
    /// </summary>
    public const int DesignPasswordMaxLength = 128;

    /// <summary>
    /// Largo mínimo configurado. Tiene que ser <see cref="DesignPasswordMinLength"/>.
    /// Lo lee el servidor de identidad (S04).
    /// </summary>
    public int PasswordMinLength { get; set; }

    /// <summary>
    /// Largo máximo configurado. Tiene que ser <see cref="DesignPasswordMaxLength"/>.
    /// Lo lee el servidor de identidad (S04).
    /// </summary>
    public int PasswordMaxLength { get; set; }

    /// <summary>
    /// Minutos de bloqueo según cuántas veces se bloqueó la cuenta desde el último
    /// inicio exitoso. Pregunta 6: 1, 5, 15 y 60 (tope).
    /// </summary>
    public static readonly int[] DesignLockoutMinutes = [1, 5, 15, 60];

    /// <summary>
    /// Iteraciones configuradas. Tienen que ser <see cref="DesignPasswordIterationCount"/>.
    /// Las lee el servidor de identidad (T06).
    /// </summary>
    public int PasswordIterationCount { get; set; }

    /// <summary>
    /// Fallos antes del bloqueo. Tienen que ser <see cref="DesignLockoutFailureLimit"/>.
    /// </summary>
    public int LockoutFailureLimit { get; set; }

    /// <summary>
    /// Duraciones del bloqueo, en minutos. Tienen que ser <see cref="DesignLockoutMinutes"/>.
    /// </summary>
    public int[] LockoutMinutes { get; set; } = [];

    /// <summary>
    /// Carpeta de <c>master.key</c>, <c>pepper.key</c> y <c>web-client.secret</c>. Vacía usa
    /// <c>~/.cryptolab/keys</c>, la misma que crea <c>keys init</c> (RS-35, RS-58).
    /// </summary>
    public string KeysPath { get; set; } = "";

    /// <summary>Límite diario de transferencias a terceros, en centavos (RS-27).</summary>
    public long DailyLimitCents { get; set; }

    /// <summary>
    /// USD 5.000 en centavos. Máximo de una transferencia a un tercero (RS-27).
    /// No es un valor que se pueda bajar en la configuración: si lo fuera, la
    /// demostración de USD 6.000 dejaría de rechazarse por operación.
    /// </summary>
    public const long DesignPerTransferLimitCents = 500_000;

    /// <summary>
    /// Máximo por transferencia a un tercero, en centavos. Tiene que ser
    /// <see cref="DesignPerTransferLimitCents"/>. Lo lee la API (T14, RNF-13).
    /// </summary>
    public long PerTransferLimitCents { get; set; }

    /// <summary>Umbral de reautenticación por acumulado de 24 horas, en centavos (RF-29).</summary>
    public long ReauthenticationThresholdCents { get; set; }

    /// <summary>
    /// Consultas del titular por usuario y por minuto. Pregunta 15 y RS-33: 10, ventana fija.
    /// Más consultas convertirían el resumen de RF-27 en un buscador de clientes.
    /// </summary>
    public const int DesignRecipientLookupsPerMinute = 10;

    /// <summary>
    /// Consultas permitidas del titular por minuto. Tienen que ser
    /// <see cref="DesignRecipientLookupsPerMinute"/>. Lo lee la API (T14, RNF-13).
    /// </summary>
    public int RecipientLookupsPerMinute { get; set; }

    /// <summary>
    /// Vida de la reautenticación, en minutos. RS-14: 2, en los dos perfiles.
    /// Un valor mayor alargaría la ventana en la que una sesión robada todavía puede
    /// usar la prueba.
    /// </summary>
    public const int DesignReauthenticationLifetimeMinutes = 2;

    /// <summary>
    /// Minutos que vive una reautenticación sin usar. Tienen que ser
    /// <see cref="DesignReauthenticationLifetimeMinutes"/>. Lo usan el servidor de
    /// identidad (T09) y la API al aceptar <c>auth_time</c> (T15). Si falta, vale 0.
    /// </summary>
    public int ReauthenticationLifetimeMinutes { get; set; }

    /// <summary>
    /// Origen de la web (BFF), sin ruta. "Valores de diseño" del plan: <c>https://localhost:7102</c>.
    /// Lo usa la barra de las páginas de gestión del servidor de identidad para volver al
    /// banco y para ir al cierre de sesión de la web (T18c).
    /// </summary>
    /// <remarks>
    /// Sale de la configuración y no del Host de la petición: un Host falso mandaría
    /// "Volver al banco" a otro sitio (OWASP Unvalidated Redirects and Forwards).
    /// </remarks>
    public string WebOrigin { get; set; } = "";

    /// <summary>Saldos iniciales de la demostración, en centavos (RF-24).</summary>
    public DemoBalancesOptions Balances { get; set; } = new();
}

/// <summary>Saldos iniciales de <c>ana</c>, <c>bruno</c>, <c>carla</c> y <c>dora</c> (RF-24, S-7).</summary>
public sealed class DemoBalancesOptions
{
    /// <summary>Corriente de <c>ana</c>, en centavos. De partida, USD 15.000.</summary>
    public long AnaCheckingCents { get; set; }

    /// <summary>Ahorro de <c>ana</c>, en centavos. De partida, USD 5.000.</summary>
    public long AnaSavingsCents { get; set; }

    /// <summary>Corriente de <c>bruno</c>, en centavos. De partida, USD 800.</summary>
    public long BrunoCheckingCents { get; set; }

    /// <summary>Ahorro de <c>bruno</c>, en centavos. De partida, USD 200.</summary>
    public long BrunoSavingsCents { get; set; }

    /// <summary>Corriente de <c>carla</c>, en centavos. De partida, USD 100.</summary>
    public long CarlaCheckingCents { get; set; }

    /// <summary>Ahorro de <c>carla</c>, en centavos. De partida, USD 1.000.</summary>
    public long CarlaSavingsCents { get; set; }

    /// <summary>Corriente de <c>dora</c>, en centavos. De partida, USD 1.000 (S-7).</summary>
    public long DoraCheckingCents { get; set; }

    /// <summary>Ahorro de <c>dora</c>, en centavos. De partida, USD 0 (S-7).</summary>
    public long DoraSavingsCents { get; set; }
}
