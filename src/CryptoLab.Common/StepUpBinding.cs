// Id del desafío de step-up: el mismo valor en el 401, en la autorización y en el access token (T18b).
namespace CryptoLab.Common;

/// <summary>
/// Liga la reautenticación a un desafío concreto (RS-18, oidc-client-registration.md §6).
/// </summary>
/// <remarks>
/// La API lo genera y lo devuelve en el <c>401</c>. La web lo envía como parámetro
/// <c>step_up_id</c> de <c>/connect/authorize</c>. El servidor de identidad lo copia al
/// access token. Solo entra un UUID canónico (36 caracteres, con guiones): otra forma
/// no se copia al token ni desbloquea la transferencia.
/// </remarks>
public static class StepUpBinding
{
    /// <summary>Parámetro de la petición de autorización y claim del access token.</summary>
    public const string ParameterName = "step_up_id";

    /// <summary>Formato que emiten la API y el servidor de identidad, y el único que se acepta.</summary>
    public static string Format(Guid id) => id.ToString("D");

    /// <summary>
    /// <c>true</c> si <paramref name="raw"/> es un UUID canónico. Un valor más largo
    /// no se parsea: no es un id que esta aplicación haya emitido.
    /// </summary>
    public static bool TryParse(string? raw, out Guid id)
    {
        id = default;
        if (raw is not { Length: 36 })
        {
            return false;
        }

        return Guid.TryParseExact(raw, "D", out id);
    }

    /// <summary>
    /// Lee <c>step_up_id</c> del <c>WWW-Authenticate</c> de RFC 9470. Acepta el valor
    /// entre comillas o como token: el parseo del encabezado puede quitar las comillas.
    /// </summary>
    public static bool TryReadChallengeId(string? header, out Guid id)
    {
        id = default;
        if (string.IsNullOrEmpty(header))
        {
            return false;
        }

        var key = ParameterName + "=";
        var start = header.IndexOf(key, StringComparison.Ordinal);
        if (start < 0)
        {
            return false;
        }

        start += key.Length;
        if (start >= header.Length)
        {
            return false;
        }

        string raw;
        if (header[start] == '"')
        {
            var end = header.IndexOf('"', start + 1);
            if (end < 0)
            {
                return false;
            }

            raw = header[(start + 1)..end];
        }
        else
        {
            var end = start;
            while (end < header.Length && header[end] is not ',' and not ' ' and not ';')
            {
                end++;
            }

            raw = header[start..end];
        }

        return TryParse(raw, out id);
    }
}
