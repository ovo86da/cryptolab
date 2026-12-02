// Auditoría de transferencias de la API (T16, RS-38, RS-39, RS-40).
// La tabla solo recibe inserciones. El log no lleva montos, cuentas, descripciones ni tokens.
using CryptoLab.Api.Data;

namespace CryptoLab.Api;

/// <summary>Escribe una transferencia aceptada o rechazada en la tabla y una línea de log sin secretos.</summary>
/// <remarks>
/// <para>
/// RS-38: fecha UTC, usuario, tipo, resultado, IP, User-Agent e id de correlación.
/// El motivo y si hubo reautenticación van en las columnas que ya tiene la tabla de
/// identidad (<see cref="AuditEvent.Cause"/> y <see cref="AuditEvent.Action"/>), para no
/// inventar otra estructura (pregunta 17).
/// </para>
/// <para>
/// No se anota el 401 de step-up: la transferencia todavía no está aceptada ni rechazada,
/// y la misma clave puede completarse después. Tampoco el reintento con la misma clave y
/// los mismos datos (eso es RS-51) ni el 409 de una clave todavía en curso.
/// </para>
/// </remarks>
public sealed class TransferAudit
{
    /// <summary>
    /// Tope del User-Agent guardado. El encabezado lo elige quien llama; 512 basta para
    /// reconocer un navegador y corta un valor enorme. El mismo tope que en el servidor
    /// de identidad. El requisito no fija el número.
    /// </summary>
    public const int UserAgentMaxLength = 512;

    /// <summary>
    /// Largo de la columna del prefijo de passkey. En la API no se escribe: la columna está
    /// para la misma estructura que el servidor de identidad, que guarda ocho caracteres (RS-39).
    /// </summary>
    public const int CredentialIdPrefixLength = 8;

    /// <summary>La transferencia se asentó.</summary>
    public const string Accepted = "transfer_accepted";

    /// <summary>La transferencia no se hizo.</summary>
    public const string Rejected = "transfer_rejected";

    /// <summary>El evento salió bien.</summary>
    public const string Success = "success";

    /// <summary>El evento no salió bien.</summary>
    public const string Failure = "failure";

    /// <summary>La aceptada consumió una reautenticación (RF-29).</summary>
    public const string StepUp = "step_up";

    /// <summary>La aceptada no necesitó reautenticación.</summary>
    public const string NoStepUp = "no_step_up";

    /// <summary>La cuenta de origen no es del sujeto, o no existe (RS-30).</summary>
    public const string ReasonNotFound = "not-found";

    /// <summary>El cuerpo no cumple el contrato. No se copia el valor (RS-39).</summary>
    public const string ReasonValidation = "validation";

    /// <summary>Origen y destino son la misma cuenta.</summary>
    public const string ReasonSameAccount = "same-account";

    /// <summary>El destino no existe. El mismo motivo para cualquier número (RS-33).</summary>
    public const string ReasonDestinationUnavailable = "destination-unavailable";

    /// <summary>Más de USD 5.000 a un tercero.</summary>
    public const string ReasonPerTransferLimit = "per-transfer-limit";

    /// <summary>Más de USD 10.000 a terceros en 24 horas.</summary>
    public const string ReasonDailyLimit = "daily-limit";

    /// <summary>El débito condicional no encontró saldo.</summary>
    public const string ReasonInsufficientFunds = "insufficient-funds";

    /// <summary>La misma clave con otros datos.</summary>
    public const string ReasonIdempotencyMismatch = "idempotency-key-mismatch";

    private readonly ApiDbContext _db;
    private readonly IHttpContextAccessor _http;
    private readonly TimeProvider _time;
    private readonly ILogger<TransferAudit> _logger;

    /// <summary>Crea el escritor. La hora sale de <paramref name="time"/>, también en las pruebas.</summary>
    public TransferAudit(
        ApiDbContext db,
        IHttpContextAccessor http,
        TimeProvider time,
        ILogger<TransferAudit> logger)
    {
        _db = db;
        _http = http;
        _time = time;
        _logger = logger;
    }

    /// <summary>
    /// Deja la fila en el contexto, sin guardarla. La transacción de la transferencia
    /// la confirma junto con el dinero o con el rechazo guardado (RS-38).
    /// </summary>
    public void Stage(TransferAuditEntry entry)
    {
        _db.AuditEvents.Add(Build(entry));
    }

    /// <summary>Inserta la fila y escribe el log. No hay operación de editar ni de borrar (RS-38).</summary>
    public async Task RecordAsync(TransferAuditEntry entry, CancellationToken cancellationToken = default)
    {
        var row = Build(entry);
        _db.AuditEvents.Add(row);
        await _db.SaveChangesAsync(cancellationToken);
        Log(row);
    }

    /// <summary>Escribe el log de filas que ya confirmó la transacción de la transferencia.</summary>
    public void LogPersisted(IEnumerable<AuditEvent> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        foreach (var row in rows)
        {
            Log(row);
        }
    }

    /// <summary>
    /// Quita saltos de línea. Aunque el valor vaya como parámetro, el formateador lo incrusta
    /// en el texto y un <c>\n</c> fabricaría otra línea (RS-40).
    /// </summary>
    public static string SingleLine(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        var buffer = new char[value.Length];
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            buffer[index] = character is '\r' or '\n' or '\u2028' or '\u2029' ? ' ' : character;
        }

        return new string(buffer);
    }

    private AuditEvent Build(TransferAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        RequireFixed(entry.EventType, Accepted, Rejected);
        RequireFixed(entry.Result, Success, Failure);
        RequireFixed(entry.StepUp, StepUp, NoStepUp);
        RequireFixed(
            entry.Reason,
            ReasonNotFound,
            ReasonValidation,
            ReasonSameAccount,
            ReasonDestinationUnavailable,
            ReasonPerTransferLimit,
            ReasonDailyLimit,
            ReasonInsufficientFunds,
            ReasonIdempotencyMismatch);

        var http = _http.HttpContext;
        return new AuditEvent
        {
            OccurredAt = entry.OccurredAt ?? _time.GetUtcNow(),
            UserId = entry.UserId,
            EventType = entry.EventType,
            Result = entry.Result,
            IpAddress = http?.Connection.RemoteIpAddress?.ToString(),
            UserAgent = Cap(http?.Request.Headers.UserAgent.ToString()),
            // El mismo id que la cabecera y el problem. No se toma de un encabezado del cliente (RS-56).
            CorrelationId = http?.TraceIdentifier ?? "",
            Action = entry.StepUp,
            Cause = entry.Reason,
        };
    }

    private void Log(AuditEvent row)
    {
        // Plantilla fija. El User-Agent va como parámetro y en una sola línea (RS-40).
        // No entra el monto, el número de cuenta, la descripción ni el token (RS-39).
        _logger.Log(
            row.Result == Success ? LogLevel.Information : LogLevel.Warning,
            "Auditoría {EventType} {Result} {UserId} {StepUp} {Reason} {CorrelationId} {ClientAddress} {UserAgent}",
            row.EventType,
            row.Result,
            row.UserId ?? "",
            row.Action ?? "",
            row.Cause ?? "",
            row.CorrelationId,
            row.IpAddress ?? "",
            SingleLine(row.UserAgent));
    }

    private static void RequireFixed(string? value, params string[] allowed)
    {
        if (value is null)
        {
            return;
        }

        if (Array.IndexOf(allowed, value) < 0)
        {
            throw new InvalidOperationException("La auditoría solo guarda textos fijos (RS-39).");
        }
    }

    private static string? Cap(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        return value.Length <= UserAgentMaxLength ? value : value[..UserAgentMaxLength];
    }
}

/// <summary>Lo que la aplicación decide guardar. La IP, el User-Agent y la correlación salen de la petición.</summary>
/// <param name="EventType"><see cref="TransferAudit.Accepted"/> o <see cref="TransferAudit.Rejected"/>.</param>
/// <param name="Result"><see cref="TransferAudit.Success"/> o <see cref="TransferAudit.Failure"/>.</param>
/// <param name="UserId">Sujeto del access token.</param>
/// <param name="StepUp"><see cref="TransferAudit.StepUp"/> o <see cref="TransferAudit.NoStepUp"/> si se aceptó.</param>
/// <param name="Reason">Motivo fijo si se rechazó.</param>
/// <param name="OccurredAt">Instante de la transferencia. Si es null, el reloj al anotar.</param>
public sealed record TransferAuditEntry(
    string EventType,
    string Result,
    string UserId,
    string? StepUp = null,
    string? Reason = null,
    DateTimeOffset? OccurredAt = null);
