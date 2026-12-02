// Lee el sujeto del access token (RS-25). Lo usan las cuentas y las transferencias.
using System.Security.Claims;

namespace CryptoLab.Api;

/// <summary>El <c>sub</c> del access token, que es el dueño de las cuentas.</summary>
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
}
