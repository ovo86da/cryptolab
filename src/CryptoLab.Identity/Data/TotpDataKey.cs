// Clave de datos del sobre de la semilla TOTP (T07, RS-07). Va cifrada con master.key.
namespace CryptoLab.Identity.Data;

/// <summary>Clave de datos con la que se cifran las semillas. La maestra no se guarda aquí.</summary>
/// <remarks>
/// Rotar <c>master.key</c> solo vuelve a cifrar esta fila: las semillas no cambian
/// (US-22 punto 4, cuando exista el comando). La versión va en cada semilla para saber
/// con qué clave de datos se cifró (RS-07).
/// </remarks>
public sealed class TotpDataKey
{
    /// <summary>Versión de la clave de datos. Hoy solo existe la 1.</summary>
    public int Version { get; set; }

    /// <summary>Clave de datos envuelta: nonce, tag y cifrado con la clave maestra.</summary>
    public byte[] WrappedKey { get; set; } = [];
}
