// Enmascarado del titular para el resumen y el historial (RF-27, RF-30).
namespace CryptoLab.Api;

/// <summary>Arma el titular enmascarado que puede ver quien transfiere.</summary>
public static class HolderNames
{
    /// <summary>
    /// Deja ver dos letras del nombre y la inicial del apellido. "Bruno Torres" queda
    /// "Br*** T.", el ejemplo de RF-27. El nombre completo no sale de la API: la consulta
    /// del destino no debe servir para leer la ficha del cliente (RS-33).
    /// </summary>
    public static string Mask(string holderName)
    {
        ArgumentNullException.ThrowIfNull(holderName);

        var parts = holderName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return "***";
        }

        var given = parts[0];
        var visible = given.Length <= 2 ? given : given[..2];
        var masked = visible + "***";
        if (parts.Length == 1)
        {
            return masked;
        }

        return masked + " " + parts[^1][0] + ".";
    }
}
