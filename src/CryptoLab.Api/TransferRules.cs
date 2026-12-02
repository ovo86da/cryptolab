// Topes de una transferencia (RS-27, RS-29, RS-33). El diario y el umbral vienen de la configuración.
namespace CryptoLab.Api;

/// <summary>Valores fijos del contrato que no están en appsettings.</summary>
/// <remarks>
/// El límite diario y el umbral los valida el arranque (<c>DailyLimitCents</c>,
/// <c>ReauthenticationThresholdCents</c>). Estos otros los fija el requisito, igual que
/// las 8 horas de sesión: no hay una clave de configuración aprobada para bajarlos.
/// </remarks>
public static class TransferRules
{
    /// <summary>
    /// 24 horas. El límite diario es una ventana móvil de este largo, no el día calendario,
    /// para que no se pueda transferir a las 23:59 y otra vez a las 00:00 (RS-27).
    /// La clave de idempotencia vive lo mismo (RS-29).
    /// </summary>
    public static readonly TimeSpan RollingWindow = TimeSpan.FromHours(24);

    /// <summary>USD 5.000 en centavos. Máximo de una transferencia a un tercero (RS-27).</summary>
    public const long PerTransferLimitCents = 500_000;

    /// <summary>
    /// Consultas del titular por usuario y por minuto, en una ventana fija.
    /// Pregunta 15 y RS-33: 10. La siguiente responde 429.
    /// </summary>
    public const int RecipientLookupsPerMinute = 10;

    /// <summary>Nombre de la política de <c>AddRateLimiter</c> para <c>GET /v1/recipients</c>.</summary>
    public const string RecipientLookupPolicy = "recipient-lookup";

    /// <summary>
    /// Desafío de RFC 9470. <c>max_age=0</c> obliga a un inicio nuevo: el de la sesión
    /// robada no sirve (US-19 ❌9, lo completa T15). El desafío guardado también es de T15.
    /// </summary>
    public const string StepUpWwwAuthenticate =
        "Bearer error=\"insufficient_user_authentication\", error_description=\"Confirma tu identidad para esta transferencia.\", max_age=0";
}
