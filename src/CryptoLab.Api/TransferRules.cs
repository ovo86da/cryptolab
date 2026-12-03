// Topes de una transferencia (RS-27, RS-29, RS-33). El diario y el umbral vienen de la configuración.
using CryptoLab.Common;

namespace CryptoLab.Api;

/// <summary>Valores fijos de la transferencia que no son montos de la configuración.</summary>
/// <remarks>
/// El diario, el umbral, el máximo por operación y las consultas del titular se leen de
/// la configuración y el arranque los comprueba (RNF-13). La ventana de 24 horas no tiene
/// clave: RS-27 y RS-29 la fijan.
/// </remarks>
public static class TransferRules
{
    /// <summary>
    /// 24 horas. El límite diario es una ventana móvil de este largo, no el día calendario,
    /// para que no se pueda transferir a las 23:59 y otra vez a las 00:00 (RS-27).
    /// La clave de idempotencia vive lo mismo (RS-29).
    /// </summary>
    public static readonly TimeSpan RollingWindow = TimeSpan.FromHours(24);

    /// <summary>Nombre de la política de <c>AddRateLimiter</c> para <c>GET /v1/recipients</c>.</summary>
    public const string RecipientLookupPolicy = "recipient-lookup";

    /// <summary>
    /// Desafío de RFC 9470. <c>max_age=0</c> obliga a un inicio nuevo: el de la sesión
    /// robada no sirve (US-19 ❌9). El id del desafío guardado se añade aparte (T18b).
    /// </summary>
    public const string StepUpWwwAuthenticate =
        "Bearer error=\"insufficient_user_authentication\", error_description=\"Confirma tu identidad para esta transferencia.\", max_age=0";

    /// <summary>
    /// El mismo desafío, con el id de esta operación. Va en el encabezado y no en el
    /// problema: el cuerpo sigue siendo el <c>Problem</c> del contrato. El id no sale
    /// del usuario; es un UUID que generó la API, así que no parte el encabezado.
    /// </summary>
    public static string StepUpChallenge(Guid id) =>
        StepUpWwwAuthenticate + ", " + StepUpBinding.ParameterName + "=\"" + StepUpBinding.Format(id) + "\"";
}
