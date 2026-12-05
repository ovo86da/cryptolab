// Auditoría y log del servidor de identidad (T11, RS-38, RS-39, RS-40).
// La tabla solo recibe inserciones. El log no lleva secretos ni el texto de un usuario que no existe.
using System.Buffers.Text;
using System.Text.Json;
using CryptoLab.Common;
using CryptoLab.Identity.Data;
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Identity;

/// <summary>Escribe un evento de seguridad en la tabla y una línea de log sin secretos.</summary>
/// <remarks>
/// <para>
/// RS-38: fecha UTC, usuario, tipo, resultado, IP, User-Agent e id de correlación.
/// El método, la acción y la causa van en columnas propias porque el requisito los pide
/// y no caben en el tipo sin perder el resultado.
/// </para>
/// <para>
/// RS-51 (catálogo completo: registro, correo, comando del instructor, rotación de claves
/// y arranques fallidos) queda fuera: es "si da el tiempo" y parte de esos flujos no existe.
/// El código de recuperación sí queda, como método del inicio, porque RS-38 pide el método.
/// Las transferencias son la auditoría de la API (T16).
/// </para>
/// </remarks>
public sealed class SecurityAudit
{
    /// <summary>Texto fijo si la cuenta no existe. RS-39: el escrito puede ser una contraseña.</summary>
    public const string UnknownUser = "usuario desconocido";

    /// <summary>
    /// Largo del prefijo del id de passkey. RS-39 pide truncarlo y no fija el número.
    /// Con ocho caracteres se distinguen las diez passkeys de una cuenta (RS-13)
    /// y el resto del id no queda en la fila ni en el log.
    /// </summary>
    public const int CredentialIdPrefixLength = 8;

    /// <summary>
    /// Tope del User-Agent guardado. El encabezado lo elige quien llama; 512 basta para
    /// reconocer un navegador y corta un valor enorme. El requisito no fija el número.
    /// </summary>
    public const int UserAgentMaxLength = 512;

    /// <summary>Causa que la petición deja antes de cerrar la cookie de aplicación.</summary>
    public const string SignOutCauseItem = "CryptoLab.SignOutCause";

    /// <summary>Usuario de la cookie, por si el cierre ocurre antes de fijar <c>HttpContext.User</c>.</summary>
    public const string SignOutUserItem = "CryptoLab.SignOutUser";

    /// <summary>Inicio de sesión que abrió cookie.</summary>
    public const string SignIn = "sign_in";

    /// <summary>Contraseña, TOTP o passkey rechazados.</summary>
    public const string SignInFailed = "sign_in_failed";

    /// <summary>La cuenta quedó bloqueada, o se intentó entrar durante el bloqueo.</summary>
    public const string Lockout = "lockout";

    /// <summary>Prueba fresca para una acción del propio servidor de identidad.</summary>
    public const string Reauthentication = "reauthentication";

    /// <summary>
    /// Una reautenticación se gastó en un cambio. <c>Action</c> es la acción con la que se
    /// consumió (RS-14, RS-38, H-18).
    /// </summary>
    public const string ReauthenticationConsumed = "reauthentication_consumed";

    /// <summary>Cambió una credencial, incluida la activación del TOTP (RS-16, RS-38).</summary>
    public const string CredentialChange = "credential_change";

    /// <summary>Se cerró la cookie de aplicación.</summary>
    public const string SignOut = "sign_out";

    /// <summary>El evento salió bien.</summary>
    public const string Success = "success";

    /// <summary>El evento no salió bien.</summary>
    public const string Failure = "failure";

    /// <summary>Solo la contraseña, antes del segundo factor.</summary>
    public const string MethodPassword = "password";

    /// <summary>Código TOTP. En un inicio completo es el segundo factor de la contraseña.</summary>
    public const string MethodTotp = "totp";

    /// <summary>Passkey. En el token el <c>amr</c> es <c>hwk</c> (RFC 8176).</summary>
    public const string MethodPasskey = "passkey";

    /// <summary>Código de recuperación usado como segundo factor.</summary>
    public const string MethodRecoveryCode = "recovery_code";

    /// <summary>Se activó el TOTP.</summary>
    public const string ActionTotpEnabled = "totp_enabled";

    /// <summary>Cambió la contraseña quien ya tenía sesión.</summary>
    public const string ActionPassword = "password";

    /// <summary>Restableció la contraseña con el enlace.</summary>
    public const string ActionPasswordReset = "password_reset";

    /// <summary>Puso contraseña quien no tenía.</summary>
    public const string ActionPasswordSet = "password_set";

    /// <summary>Generó códigos de recuperación nuevos.</summary>
    public const string ActionRecoveryCodes = "recovery_codes";

    /// <summary>Agregó una passkey.</summary>
    public const string ActionPasskeyAdded = "passkey_added";

    /// <summary>Cambió el nombre de una passkey.</summary>
    public const string ActionPasskeyRenamed = "passkey_renamed";

    /// <summary>Eliminó una passkey.</summary>
    public const string ActionPasskeyRemoved = "passkey_removed";

    /// <summary>La reautenticación era para agregar una passkey.</summary>
    public const string ActionAddPasskey = "add_passkey";

    /// <summary>La reautenticación era para eliminar una passkey.</summary>
    public const string ActionDeletePasskey = "delete_passkey";

    /// <summary>La reautenticación era para cambiar la contraseña (S01, RS-14).</summary>
    public const string ActionChangePassword = "change_password";

    /// <summary>La reautenticación era para regenerar los códigos de recuperación (S01, RS-14).</summary>
    public const string ActionRegenerateRecoveryCodes = "regenerate_recovery_codes";

    /// <summary>La reautenticación no dijo la página. No se copia la URL (RS-40).</summary>
    public const string ActionUnspecified = "unspecified";

    /// <summary>Quien tenía la sesión eligió cerrarla.</summary>
    public const string CauseUser = "user";

    /// <summary>Cierre de OpenID Connect (<c>end_session</c>).</summary>
    public const string CauseEndSession = "end_session";

    /// <summary>Pasaron las horas de tope desde <c>auth_time</c> (RS-19).</summary>
    public const string CauseAbsoluteLifetime = "absolute_lifetime";

    /// <summary>El sello ya no coincide: otra sesión cambió una credencial o se cerraron las demás (RS-22).</summary>
    public const string CauseSecurityStamp = "security_stamp";

    /// <summary>La persona borró su cuenta y con ella la sesión.</summary>
    public const string CauseAccountDeleted = "account_deleted";

    private readonly ApplicationDbContext _db;
    private readonly IHttpContextAccessor _http;
    private readonly TimeProvider _time;
    private readonly ILogger<SecurityAudit> _logger;

    /// <summary>Crea el escritor. La hora sale de <paramref name="time"/>, también en las pruebas.</summary>
    public SecurityAudit(
        ApplicationDbContext db,
        IHttpContextAccessor http,
        TimeProvider time,
        ILogger<SecurityAudit> logger)
    {
        _db = db;
        _http = http;
        _time = time;
        _logger = logger;
    }

    /// <summary>Deja la causa para el cierre de la cookie de aplicación en esta petición.</summary>
    public void NoteSignOutCause(string cause)
    {
        var http = _http.HttpContext;
        if (http is not null)
        {
            http.Items[SignOutCauseItem] = cause;
        }
    }

    /// <summary>
    /// Traduce la URL de regreso a una acción fija. Una URL con saltos de línea no llega:
    /// <see cref="LocalReturnUrl"/> ya la rechaza, y aquí no se copia el texto (RS-40).
    /// </summary>
    public static string ReauthenticationAction(string? returnUrl)
    {
        var local = LocalReturnUrl.Normalize(returnUrl);
        if (local.Contains("/Account/Manage/DeletePasskey", StringComparison.Ordinal))
        {
            return ActionDeletePasskey;
        }

        if (local.Contains("/Account/Manage/Passkeys", StringComparison.Ordinal))
        {
            return ActionAddPasskey;
        }

        if (local.Contains("/Account/Manage/ChangePassword", StringComparison.Ordinal))
        {
            return ActionChangePassword;
        }

        if (local.Contains("/Account/Manage/GenerateRecoveryCodes", StringComparison.Ordinal))
        {
            return ActionRegenerateRecoveryCodes;
        }

        return ActionUnspecified;
    }

    /// <summary>Ocho caracteres del id, solo del alfabeto base64url (RS-39, RS-40).</summary>
    public static string? CredentialPrefix(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        var buffer = new char[CredentialIdPrefixLength];
        var written = 0;
        foreach (var character in value)
        {
            if (character is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_')
            {
                buffer[written++] = character;
                if (written == CredentialIdPrefixLength)
                {
                    break;
                }
            }
        }

        return written == 0 ? null : new string(buffer, 0, written);
    }

    /// <summary>Prefijo del id en bytes, el mismo que muestra la lista en base64url.</summary>
    public static string? CredentialPrefix(byte[]? credentialId) =>
        credentialId is null || credentialId.Length == 0
            ? null
            : CredentialPrefix(Base64Url.EncodeToString(credentialId));

    /// <summary>
    /// Lee solo la propiedad <c>id</c> de la respuesta WebAuthn. El JSON completo no se registra:
    /// trae el challenge y la firma (RS-39).
    /// </summary>
    public static string? CredentialPrefixFromJson(string? credentialJson)
    {
        if (string.IsNullOrEmpty(credentialJson))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(credentialJson);
            if (document.RootElement.TryGetProperty("id", out var id)
                && id.ValueKind == JsonValueKind.String)
            {
                return CredentialPrefix(id.GetString());
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    /// <summary>Inserta la fila y escribe el log. No hay operación de editar ni de borrar (RS-38).</summary>
    public async Task RecordAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var http = _http.HttpContext;
        var userAgent = Cap(http?.Request.Headers.UserAgent.ToString());
        var correlationId = http?.TraceIdentifier ?? "";
        var ip = http?.Connection.RemoteIpAddress?.ToString();
        var row = new AuditEvent
        {
            OccurredAt = _time.GetUtcNow(),
            UserId = entry.UserId,
            Subject = entry.Subject,
            EventType = entry.EventType,
            Result = entry.Result,
            IpAddress = ip,
            UserAgent = userAgent,
            CorrelationId = correlationId,
            Method = entry.Method,
            Action = entry.Action,
            Cause = entry.Cause,
            CredentialIdPrefix = entry.CredentialIdPrefix,
        };
        _db.AuditEvents.Add(row);
        await _db.SaveChangesAsync(cancellationToken);
        WriteLog(entry, correlationId, ip, userAgent);
    }

    /// <summary>
    /// Quita saltos de línea. Aunque el valor vaya como parámetro, el formateador lo incrusta
    /// en el texto y un <c>\n</c> fabricaría otra línea (RS-40, US-23 ❌5).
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

    private void WriteLog(AuditEntry entry, string correlationId, string? ip, string? userAgent)
    {
        // Plantilla fija. Nada de lo que escribió la persona se concatena, y lo que puede
        // ser una contraseña (el usuario que no existe) no entra: va el texto fijo (RS-39, RS-40).
        _logger.Log(
            entry.Result == Success ? LogLevel.Information : LogLevel.Warning,
            "Auditoría {EventType} {Result} {UserId} {Subject} {Method} {Action} {Cause} {CredentialIdPrefix} {CorrelationId} {ClientAddress} {UserAgent}",
            entry.EventType,
            entry.Result,
            entry.UserId ?? "",
            entry.Subject ?? "",
            entry.Method ?? "",
            entry.Action ?? "",
            entry.Cause ?? "",
            entry.CredentialIdPrefix ?? "",
            correlationId,
            ip ?? "",
            SingleLine(userAgent));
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
/// <param name="EventType">Uno de los tipos de <see cref="SecurityAudit"/>.</param>
/// <param name="Result"><see cref="SecurityAudit.Success"/> o <see cref="SecurityAudit.Failure"/>.</param>
/// <param name="UserId">Id de Identity, o null.</param>
/// <param name="Subject">Solo <see cref="SecurityAudit.UnknownUser"/>, o null.</param>
/// <param name="Method">Método, cuando el evento lo tiene.</param>
/// <param name="Action">Cambio o acción de la reautenticación.</param>
/// <param name="Cause">Causa del cierre de sesión.</param>
/// <param name="CredentialIdPrefix">Prefijo ya truncado.</param>
public sealed record AuditEntry(
    string EventType,
    string Result,
    string? UserId,
    string? Subject = null,
    string? Method = null,
    string? Action = null,
    string? Cause = null,
    string? CredentialIdPrefix = null);
