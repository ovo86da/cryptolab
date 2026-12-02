// Reautenticación de un solo uso para agregar o eliminar una passkey (T09, RS-14).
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
/// </remarks>
public sealed class ReauthenticationGrantStore
{
    private readonly ApplicationDbContext _db;
    private readonly TimeProvider _time;
    private readonly IOptions<CryptoLabOptions> _options;

    /// <summary>Crea el almacén. <paramref name="time"/> es el reloj de las pruebas.</summary>
    public ReauthenticationGrantStore(
        ApplicationDbContext db,
        TimeProvider time,
        IOptions<CryptoLabOptions> options)
    {
        _db = db;
        _time = time;
        _options = options;
    }

    /// <summary>Anota una reautenticación que acaba de pasar. No abre otra sesión.</summary>
    public async Task GrantAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        _db.ReauthenticationGrants.Add(new ReauthenticationGrant
        {
            UserId = user.Id,
            CreatedAtUnixMilliseconds = _time.GetUtcNow().ToUnixTimeMilliseconds(),
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Hay una prueba vigente, sin consumirla.</summary>
    public Task<bool> HasFreshAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var cutoff = CutoffMilliseconds();
        return _db.ReauthenticationGrants.AnyAsync(
            grant => grant.UserId == user.Id
                && grant.ConsumedAtUnixMilliseconds == null
                && grant.CreatedAtUnixMilliseconds > cutoff,
            cancellationToken);
    }

    /// <summary>
    /// Consume una prueba vigente y, si <paramref name="change"/> termina bien, confirma
    /// las dos cosas juntas. Si el cambio falla, la prueba sigue disponible.
    /// </summary>
    public async Task<bool> ConsumeAndAsync(
        ApplicationUser user,
        Func<Task<bool>> change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(change);

        // La misma transacción que la passkey: consumir y no guardar dejaría la prueba
        // gastada sin la operación, o al revés (RS-14, "consumida en la misma operación").
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        if (!await TryConsumeAsync(user, cancellationToken))
        {
            return false;
        }

        if (!await change())
        {
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<bool> TryConsumeAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        var cutoff = CutoffMilliseconds();
        var candidateId = await _db.ReauthenticationGrants
            .Where(grant => grant.UserId == user.Id
                && grant.ConsumedAtUnixMilliseconds == null
                && grant.CreatedAtUnixMilliseconds > cutoff)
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
