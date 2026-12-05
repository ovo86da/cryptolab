// Reautenticación de un solo uso para las acciones sensibles del servidor de identidad:
// agregar o eliminar una passkey, cambiar la contraseña y regenerar los códigos (T09, S01).
// Queda ligada a la sesión y a la acción para la que se pidió (S04, RS-14, H-18).
using System.Security.Claims;
using CryptoLab.Common;
using CryptoLab.Identity.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CryptoLab.Identity;

/// <summary>Guarda y consume la reautenticación en la base del servidor de identidad.</summary>
/// <remarks>
/// La fila no es la cookie de sesión. Quien robó una sesión recién creada no tiene esta
/// fila: el inicio no la escribe (US-03 ❌5). Una segunda llamada, con la primera ya
/// confirmada, no consume. Basta una de las dos condiciones: el <c>SELECT</c> solo toma
/// una fila sin consumir, y el <c>UPDATE</c> no marca una que ya lo está (US-03 ❌7).
/// Dos llamadas a la vez se cruzan dentro de la transacción: la segunda espera el
/// bloqueo de escritura y, al entrar, ya no hay fila libre (US-03 ❌10). Si el cambio
/// falla, la transacción deshace el consumo (RS-14, la misma operación).
/// <para>
/// Cada búsqueda filtra también por el id de la sesión (el claim
/// <see cref="CryptoLabSignInManager.SessionIdClaim"/>) y por la acción. Sin esos filtros,
/// la reautenticación hecha para agregar una passkey regeneraba los códigos (US-05 ❌10) y
/// la de una sesión servía en otra sesión del mismo usuario (US-05 ❌11). La copia exacta
/// de la cookie es la misma sesión: esa limitación es RS-64.
/// </para>
/// </remarks>
public sealed class ReauthenticationGrantStore
{
    private readonly ApplicationDbContext _db;
    private readonly TimeProvider _time;
    private readonly IOptions<CryptoLabOptions> _options;
    private readonly SecurityAudit _audit;

    /// <summary>Crea el almacén. <paramref name="time"/> es el reloj de las pruebas.</summary>
    public ReauthenticationGrantStore(
        ApplicationDbContext db,
        TimeProvider time,
        IOptions<CryptoLabOptions> options,
        SecurityAudit audit)
    {
        _db = db;
        _time = time;
        _options = options;
        _audit = audit;
    }

    /// <summary>
    /// Las acciones que una reautenticación puede autorizar. Son los valores de
    /// <see cref="SecurityAudit.ReauthenticationAction"/>, salvo
    /// <see cref="SecurityAudit.ActionUnspecified"/>, que no autoriza nada.
    /// </summary>
    public static IReadOnlySet<string> Actions { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        SecurityAudit.ActionAddPasskey,
        SecurityAudit.ActionDeletePasskey,
        SecurityAudit.ActionChangePassword,
        SecurityAudit.ActionRegenerateRecoveryCodes,
    };

    /// <summary>
    /// Anota una reautenticación que acaba de pasar, para esta sesión y esta acción.
    /// No abre otra sesión. Devuelve false si no la puede ligar.
    /// </summary>
    /// <remarks>
    /// Una cookie sin id de sesión (emitida antes de S04) o una acción fuera del catálogo
    /// no reciben una fila: una fila sin sesión o sin acción serviría para cualquiera.
    /// </remarks>
    public async Task<bool> GrantAsync(
        ApplicationUser user,
        ClaimsPrincipal session,
        string action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var sessionId = CryptoLabSignInManager.ReadSessionId(session);
        if (sessionId is null || !Actions.Contains(action))
        {
            return false;
        }

        _db.ReauthenticationGrants.Add(new ReauthenticationGrant
        {
            UserId = user.Id,
            SessionId = sessionId,
            Action = action,
            CreatedAtUnixMilliseconds = _time.GetUtcNow().ToUnixTimeMilliseconds(),
        });
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>Hay una prueba vigente de esta sesión para esta acción, sin consumirla.</summary>
    public Task<bool> HasFreshAsync(
        ApplicationUser user,
        ClaimsPrincipal session,
        string action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var sessionId = CryptoLabSignInManager.ReadSessionId(session);
        if (sessionId is null)
        {
            return Task.FromResult(false);
        }

        return Fresh(user, sessionId, action).AnyAsync(cancellationToken);
    }

    /// <summary>
    /// Consume una prueba vigente de esta sesión para esta acción y, si
    /// <paramref name="change"/> termina bien, confirma las dos cosas juntas, con la fila de
    /// auditoría que anota la acción con la que se consumió. Si el cambio falla, la prueba
    /// sigue disponible.
    /// </summary>
    public async Task<bool> ConsumeAndAsync(
        ApplicationUser user,
        ClaimsPrincipal session,
        string action,
        Func<Task<bool>> change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(change);
        var sessionId = CryptoLabSignInManager.ReadSessionId(session);
        if (sessionId is null)
        {
            return false;
        }

        // La misma transacción que el cambio: consumir y no guardar dejaría la prueba
        // gastada sin la operación, o al revés (RS-14, "consumida en la misma operación").
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        if (!await TryConsumeAsync(user, sessionId, action, cancellationToken))
        {
            return false;
        }

        if (!await change())
        {
            return false;
        }

        // La acción sale de la fila consumida, no del ReturnUrl con que se pidió: es la que
        // de verdad autorizó el cambio (RS-38, H-18). Va en la misma transacción.
        await _audit.RecordAsync(
            new AuditEntry(SecurityAudit.ReauthenticationConsumed, SecurityAudit.Success, user.Id, Action: action),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private IQueryable<ReauthenticationGrant> Fresh(ApplicationUser user, string sessionId, string action)
    {
        var cutoff = CutoffMilliseconds();
        return _db.ReauthenticationGrants.Where(grant => grant.UserId == user.Id
            && grant.SessionId == sessionId
            && grant.Action == action
            && grant.ConsumedAtUnixMilliseconds == null
            && grant.CreatedAtUnixMilliseconds > cutoff);
    }

    private async Task<bool> TryConsumeAsync(
        ApplicationUser user,
        string sessionId,
        string action,
        CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        var candidateId = await Fresh(user, sessionId, action)
            .OrderByDescending(grant => grant.Id)
            .Select(grant => grant.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (candidateId == 0)
        {
            return false;
        }

        // Basta esta condición o el filtro del SELECT (US-03 ❌7).
        var rows = await _db.ReauthenticationGrants
            .Where(grant => grant.Id == candidateId && grant.ConsumedAtUnixMilliseconds == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(grant => grant.ConsumedAtUnixMilliseconds, now),
                cancellationToken);
        return rows == 1;
    }

    private long CutoffMilliseconds()
    {
        var lifetime = TimeSpan.FromMinutes(_options.Value.ReauthenticationLifetimeMinutes);
        // En el instante exacto de los 2 minutos ya venció (RS-14: vence en 2 minutos).
        return _time.GetUtcNow().ToUnixTimeMilliseconds() - (long)lifetime.TotalMilliseconds;
    }
}
