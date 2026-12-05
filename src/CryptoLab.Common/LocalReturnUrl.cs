// ReturnUrl del servidor de identidad y de /login de la web. Solo se sigue una ruta del
// propio sitio (T07, US-01 ❌10, S02). Una sola copia para los dos: H-04 salió de que la
// web tenía su propio filtro y no rechazaba los caracteres de control.
namespace CryptoLab.Common;

/// <summary>Normaliza la URL de regreso para que no salga del sitio que la recibe.</summary>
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

    /// <summary>
    /// Tabuladores y saltos de línea: el parser de URL del navegador los quita antes de
    /// resolver (WHATWG URL, "remove all ASCII tab or newline"), así que <c>/\t/sitio</c>
    /// se vuelve <c>//sitio</c>, otro host (H-04). Un \n en la cabecera Location, además,
    /// lo rechaza Kestrel con un 500.
    /// </summary>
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
