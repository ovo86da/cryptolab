// Lee el sujeto, el auth_time y el step_up_id del access token (RS-25, RS-14, T18b).
using System.Globalization;
using System.Security.Claims;
using CryptoLab.Common;

namespace CryptoLab.Api;

/// <summary>Claims del access token que la API lee ella misma.</summary>
public static class ApiSubject
{
    /// <summary>
    /// Lee <c>sub</c> tal como lo emite OpenIddict. No se usa <c>NameIdentifier</c>:
    /// con <c>MapInboundClaims</c> en false son claims distintos, y aceptar el largo
    /// permitiría un token que no trae el sujeto que la API espera (RS-25).
    /// </summary>
    public static string? Read(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var subject = principal.FindFirst("sub")?.Value;
        return string.IsNullOrEmpty(subject) ? null : subject;
    }

    /// <summary>
    /// Lee <c>auth_time</c> del access token. Devuelve null si falta o no es un entero.
    /// </summary>
    /// <remarks>
    /// La API no acepta un indicador de "reautenticado" que ponga la web: solo este claim
    /// estándar, y después lo compara con el desafío que guardó ella (RS-14, RS-18).
    /// </remarks>
    public static long? ReadAuthTime(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var value = principal.FindFirst("auth_time")?.Value;
        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix)
            ? unix
            : null;
    }

    /// <summary>
    /// Lee <c>step_up_id</c> del access token. Devuelve null si falta o no es el UUID canónico.
    /// </summary>
    /// <remarks>
    /// Lo pone el servidor de identidad, no la web. Sin este claim, un <c>auth_time</c>
    /// reciente de otra operación desbloquearía un desafío anterior (T18b, RS-18).
    /// </remarks>
    public static Guid? ReadStepUpId(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var value = principal.FindFirst(StepUpBinding.ParameterName)?.Value;
        return StepUpBinding.TryParse(value, out var id) ? id : null;
    }
}
