// Fila de una reautenticación en el servidor de identidad. Sirve para una sola
// operación de passkey y vence a los 2 minutos (T09, RS-14).
namespace CryptoLab.Identity.Data;

/// <summary>Prueba de que quien tiene la sesión acaba de demostrar un factor.</summary>
/// <remarks>
/// No es un claim de la cookie: el inicio de sesión también la tiene, y RS-14 no deja
/// que el inicio cuente. Se consume en la misma transacción que agrega o elimina la passkey.
/// </remarks>
public sealed class ReauthenticationGrant
{
    /// <summary>Identidad de la fila.</summary>
    public long Id { get; set; }

    /// <summary>Usuario que se reautenticó. Tiene que ser el de la sesión.</summary>
    public string UserId { get; set; } = "";

    /// <summary>Instante en que se concedió, en milisegundos Unix. El reloj es el inyectado.</summary>
    public long CreatedAtUnixMilliseconds { get; set; }

    /// <summary>
    /// Instante en que una operación la usó. Null mientras sigue disponible.
    /// Un segundo uso ve este valor y no pasa (US-03 ❌7).
    /// </summary>
    public long? ConsumedAtUnixMilliseconds { get; set; }
}
