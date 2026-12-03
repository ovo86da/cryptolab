// Claves de laboratorio que el servidor de identidad carga al arrancar (RS-35, T03).
// El material no se registra: robar el log no debe equivaler a robar los .key (RS-39).
namespace CryptoLab.Common;

/// <summary>
/// Contenido de <c>master.key</c> y <c>pepper.key</c>. Solo lo carga el servidor de identidad.
/// </summary>
/// <remarks>
/// Es el patrón de laboratorio de RS-35: el archivo está en la misma máquina que la base.
/// En producción cada clave iría en un KMS o un HSM. La aplicación nunca genera una clave
/// que falte: si el archivo no está, no arranca.
/// </remarks>
public sealed class LabKeys
{
    /// <summary>Crea el material ya leído de disco.</summary>
    public LabKeys(byte[] master, byte[] pepper, string webClientSecret)
    {
        Master = master;
        Pepper = pepper;
        WebClientSecret = webClientSecret;
    }

    /// <summary>Clave maestra de la semilla TOTP (RS-35).</summary>
    public byte[] Master { get; }

    /// <summary>Pepper del hash de contraseñas (RS-35).</summary>
    public byte[] Pepper { get; }

    /// <summary>
    /// Secreto del cliente <c>cryptolab-web</c>, el texto de <c>web-client.secret</c> (RS-58).
    /// OpenIddict lo guarda con hash; este valor no se escribe en el log.
    /// </summary>
    public string WebClientSecret { get; }

    /// <summary>No incluye el material: un log de esta instancia no puede filtrar las claves (RS-39).</summary>
    public override string ToString() => nameof(LabKeys);
}

/// <summary>Dónde queda el par de claves después de un arranque válido del servidor de identidad.</summary>
public sealed class LabKeyHolder
{
    /// <summary>Claves cargadas, o <c>null</c> si este proceso no es el servidor de identidad.</summary>
    public LabKeys? Current { get; private set; }

    /// <summary>Guarda el par que acaba de validar el arranque.</summary>
    public void Set(LabKeys keys) => Current = keys;

    /// <inheritdoc />
    public override string ToString() => nameof(LabKeyHolder);
}

/// <summary>Secreto del cliente confidencial que la web lee al arrancar (RS-58).</summary>
public sealed class WebClientSecretHolder
{
    /// <summary>Texto de <c>web-client.secret</c>, o <c>null</c> si este proceso no es la web.</summary>
    public string? Current { get; private set; }

    /// <summary>Guarda el secreto que acaba de validar el arranque.</summary>
    public void Set(string secret) => Current = secret;

    /// <summary>No incluye el secreto: un log de esta instancia no puede filtrarlo (RS-39).</summary>
    public override string ToString() => nameof(WebClientSecretHolder);
}
