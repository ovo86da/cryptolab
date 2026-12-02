// Lee el sujeto y el auth_time del access token (RS-25, RS-14). Lo usan las cuentas y las transferencias.
using System.Globalization;
using System.Security.Claims;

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
}
