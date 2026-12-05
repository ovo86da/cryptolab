// Fila de una reautenticación en el servidor de identidad. Sirve para una sola
// operación, de la sesión y la acción que la pidieron, y vence a los 2 minutos (T09, S04, RS-14).
namespace CryptoLab.Identity.Data;

/// <summary>Prueba de que quien tiene la sesión acaba de demostrar un factor.</summary>
/// <remarks>
/// No es un claim de la cookie: el inicio de sesión también la tiene, y RS-14 no deja
/// que el inicio cuente. Se consume en la misma transacción que el cambio de credencial.
/// </remarks>
public sealed class ReauthenticationGrant
{
    /// <summary>Identidad de la fila.</summary>
    public long Id { get; set; }

    /// <summary>Usuario que se reautenticó. Tiene que ser el de la sesión.</summary>
    public string UserId { get; set; } = "";

    /// <summary>
    /// Id de la sesión que se reautenticó (<see cref="CryptoLabSignInManager.SessionIdClaim"/>).
    /// Otra sesión del mismo usuario no la consume (US-05 ❌11).
    /// </summary>
    public string SessionId { get; set; } = "";

    /// <summary>
    /// Acción para la que se pidió, del catálogo de <see cref="ReauthenticationGrantStore.Actions"/>.
    /// No sirve para otra acción (US-05 ❌10).
    /// </summary>
    public string Action { get; set; } = "";

    /// <summary>Instante en que se concedió, en milisegundos Unix. El reloj es el inyectado.</summary>
    public long CreatedAtUnixMilliseconds { get; set; }

    /// <summary>
    /// Instante en que una operación la usó. Null mientras sigue disponible.
    /// Un segundo uso ve este valor y no pasa (US-03 ❌7).
    /// </summary>
    public long? ConsumedAtUnixMilliseconds { get; set; }
}
