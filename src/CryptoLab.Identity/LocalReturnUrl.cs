// ReturnUrl de las páginas de inicio. Solo se sigue una ruta de este sitio (T07, US-01 ❌10).
namespace CryptoLab.Identity;

/// <summary>Normaliza la URL de regreso para que no salga del servidor de identidad.</summary>
/// <remarks>
/// La plantilla (<c>IdentityRedirectManager</c> de <c>blazor -au Individual</c>) acepta
/// cualquier URI relativa bien formada y solo rechaza las que empiezan por <c>//</c>.
/// <c>/\sitio</c> pasa esa prueba y el navegador la lee como <c>//sitio</c> (T-29).
/// La regla de aquí es la de <c>UrlHelperBase.IsLocalUrl</c> (ASP.NET Core 10), más las
/// rutas relativas sin esquema que la plantilla usa (<c>Account/Lockout</c>).
/// </remarks>
public static class LocalReturnUrl
{
    /// <summary>Ruta local, o vacía si la URL es absoluta, de otro host o ambigua.</summary>
    public static string Normalize(string? url)
    {
        if (string.IsNullOrEmpty(url) || HasControl(url))
        {
            return "";
        }

        if (url[0] == '/')
        {
            // /foo es local. //foo y /\foo el navegador los manda a otro host.
            if (url.Length > 1 && url[1] is '/' or '\\')
            {
                return "";
            }

            return url;
        }

        if (url[0] == '\\')
        {
            return "";
        }

        if (url.StartsWith("~/", StringComparison.Ordinal))
        {
            return url;
        }

        // Account/LoginWith2fa no lleva esquema. javascript: o https: sí.
        if (url.Contains(':', StringComparison.Ordinal) || url.Contains('\\', StringComparison.Ordinal))
        {
            return "";
        }

        return url;
    }

    private static bool HasControl(string url)
    {
        foreach (var character in url)
        {
            if (char.IsControl(character))
            {
                return true;
            }
        }

        return false;
    }
}
