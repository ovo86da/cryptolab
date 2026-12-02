// Fila de la auditoría de la API. Solo se inserta (T16, RS-38, pregunta 17).
namespace CryptoLab.Api.Data;

/// <summary>Un hecho de una transferencia ya ocurrido. No se edita ni se borra.</summary>
/// <remarks>
/// La tabla vive en la base de la API. Las columnas son las de la auditoría del servidor
/// de identidad: misma estructura y el mismo id de correlación (pregunta 17). El motivo
/// del rechazo va en <see cref="Cause"/> y si hubo reautenticación, en <see cref="Action"/>.
/// El log técnico es otro canal.
/// </remarks>
public sealed class AuditEvent
{
    /// <summary>Identidad de la fila. La asigna la base.</summary>
    public long Id { get; set; }

    /// <summary>Cuándo ocurrió, en UTC. El reloj es el <c>TimeProvider</c> inyectado.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Sujeto (<c>sub</c>) del access token. Es el id del usuario en esta base.</summary>
    public string? UserId { get; set; }

    /// <summary>
    /// Sin uso en la API. La columna existe para que la tabla tenga la misma estructura
    /// que la del servidor de identidad (pregunta 17).
    /// </summary>
    public string? Subject { get; set; }

    /// <summary>Tipo del evento: transferencia aceptada o rechazada.</summary>
    public string EventType { get; set; } = "";

    /// <summary><c>success</c> o <c>failure</c>.</summary>
    public string Result { get; set; } = "";

    /// <summary>IP de la conexión. La pone el servidor, no un encabezado que elija quien llama.</summary>
    public string? IpAddress { get; set; }

    /// <summary>User-Agent tal como llegó. En el log va en una sola línea (RS-40).</summary>
    public string? UserAgent { get; set; }

    /// <summary>Id de correlación de la petición (<c>HttpContext.TraceIdentifier</c>, RS-38).</summary>
    public string CorrelationId { get; set; } = "";

    /// <summary>
    /// Sin uso en la API. La columna existe para la misma estructura (pregunta 17).
    /// </summary>
    public string? Method { get; set; }

    /// <summary>
    /// En una aceptada: <c>step_up</c> o <c>no_step_up</c>. Así la fila dice si hubo
    /// reautenticación sin mirar otra tabla (RS-38).
    /// </summary>
    public string? Action { get; set; }

    /// <summary>
    /// Motivo fijo del rechazo (<c>not-found</c>, <c>daily-limit</c>, …). Nunca un texto
    /// que haya escrito quien llama (RS-39, RS-40).
    /// </summary>
    public string? Cause { get; set; }

    /// <summary>
    /// Sin uso en la API. La columna existe para la misma estructura (pregunta 17).
    /// </summary>
    public string? CredentialIdPrefix { get; set; }
}
