// Fila de la auditoría del servidor de identidad. Solo se inserta (T11, RS-38, pregunta 17).
namespace CryptoLab.Identity.Data;

/// <summary>Un hecho de seguridad ya ocurrido. No se edita ni se borra.</summary>
/// <remarks>
/// La tabla vive en la base del servidor de identidad. Las transferencias van en la de la API,
/// con las mismas columnas y el mismo id de correlación (pregunta 17). El log técnico es otro canal.
/// </remarks>
public sealed class AuditEvent
{
    /// <summary>Identidad de la fila. La asigna la base.</summary>
    public long Id { get; set; }

    /// <summary>Cuándo ocurrió, en UTC. El reloj es el <c>TimeProvider</c> inyectado.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Id del usuario cuando la cuenta existe. Null si no se pudo atribuir.</summary>
    public string? UserId { get; set; }

    /// <summary>
    /// Texto fijo cuando el usuario no existe: <c>usuario desconocido</c>.
    /// Nunca el texto que se escribió (RS-39).
    /// </summary>
    public string? Subject { get; set; }

    /// <summary>Tipo del evento: inicio, fallo, bloqueo, cambio de credencial, reautenticación o cierre.</summary>
    public string EventType { get; set; } = "";

    /// <summary><c>success</c> o <c>failure</c>.</summary>
    public string Result { get; set; } = "";

    /// <summary>IP de la conexión. La pone el servidor, no un encabezado que elija quien llama.</summary>
    public string? IpAddress { get; set; }

    /// <summary>User-Agent tal como llegó. En el log va en una sola línea (RS-40).</summary>
    public string? UserAgent { get; set; }

    /// <summary>Id de correlación de la petición (<c>HttpContext.TraceIdentifier</c>, RS-38).</summary>
    public string CorrelationId { get; set; } = "";

    /// <summary>Método del inicio o del fallo: contraseña, TOTP, passkey o código de recuperación.</summary>
    public string? Method { get; set; }

    /// <summary>Acción pedida: el cambio de credencial, o para qué se reautenticó.</summary>
    public string? Action { get; set; }

    /// <summary>Por qué se cerró la sesión, cuando el evento es un cierre.</summary>
    public string? Cause { get; set; }

    /// <summary>Prefijo del id de la passkey. El id completo no se guarda (RS-39).</summary>
    public string? CredentialIdPrefix { get; set; }
}
