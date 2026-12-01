// Almacén de Identity: la semilla TOTP va cifrada y los códigos de recuperación, con hash (T07).
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Identity;

/// <summary>
/// <see cref="UserStore{TUser, TRole, TContext}"/> de CryptoLab. Cifra la semilla y
/// guarda el hash de los códigos de recuperación.
/// </summary>
public sealed class CryptoLabUserStore : UserStore<ApplicationUser, IdentityRole, ApplicationDbContext>
{
    private const string LoginProvider = "[AspNetUserStore]";
    private const string AuthenticatorKeyTokenName = "AuthenticatorKey";
    private const string RecoveryCodeTokenName = "RecoveryCodes";
    private const string TotpStepTokenName = "TotpLastStep";

    private readonly TotpSeedProtector _protector;

    /// <summary>Crea el almacén. <paramref name="protector"/> cifra la semilla de cada fila.</summary>
    public CryptoLabUserStore(
        ApplicationDbContext context,
        TotpSeedProtector protector,
        IdentityErrorDescriber? describer = null)
        : base(context, describer)
    {
        _protector = protector;
    }

    /// <summary>Guarda la semilla cifrada. El texto que llega es el de la app autenticadora.</summary>
    public override Task SetAuthenticatorKeyAsync(ApplicationUser user, string key, CancellationToken cancellationToken)
    {
        var stored = _protector.Protect(user.Id, key);
        return SetTokenAsync(user, LoginProvider, AuthenticatorKeyTokenName, stored, cancellationToken);
    }

    /// <summary>Devuelve la semilla en claro, o null si el sobre no es de esta fila.</summary>
    public override async Task<string?> GetAuthenticatorKeyAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var stored = await GetTokenAsync(user, LoginProvider, AuthenticatorKeyTokenName, cancellationToken);
        if (stored is null || !_protector.TryUnprotect(user.Id, stored, out var key))
        {
            return null;
        }

        return key;
    }

    /// <summary>Sustituye los códigos. Lo que se guarda es el hash, nunca el texto (RS-09).</summary>
    public override Task ReplaceCodesAsync(
        ApplicationUser user,
        IEnumerable<string> recoveryCodes,
        CancellationToken cancellationToken)
    {
        var dataKey = _protector.DataKey;
        var merged = string.Join(';', recoveryCodes.Select(code => RecoveryCodeHasher.Hash(dataKey, code)));
        return SetTokenAsync(user, LoginProvider, RecoveryCodeTokenName, merged, cancellationToken);
    }

    /// <summary>
    /// Canjea un código. Recorre todos los hash y no se detiene en el primero, para no
    /// delatar cuál coincidió por el tiempo. El que coincide se quita.
    /// </summary>
    public override async Task<bool> RedeemCodeAsync(ApplicationUser user, string code, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var merged = await GetTokenAsync(user, LoginProvider, RecoveryCodeTokenName, cancellationToken) ?? "";
        if (merged.Length == 0)
        {
            return false;
        }

        var parts = merged.Split(';');
        var dataKey = _protector.DataKey;
        var match = -1;
        for (var index = 0; index < parts.Length; index++)
        {
            if (RecoveryCodeHasher.Matches(dataKey, parts[index], code))
            {
                match = index;
            }
        }

        if (match < 0)
        {
            return false;
        }

        var remaining = parts.Where((_, index) => index != match);
        await SetTokenAsync(user, LoginProvider, RecoveryCodeTokenName, string.Join(';', remaining), cancellationToken);
        return true;
    }

    /// <summary>
    /// Avanza el último paso TOTP aceptado solo si sigue siendo el valor leído.
    /// Dos peticiones con el mismo código no pueden ganar las dos (US-01 ❌11).
    /// </summary>
    public async Task<bool> TryAdvanceTotpStepAsync(ApplicationUser user, long step, CancellationToken cancellationToken)
    {
        var current = await Context.Set<IdentityUserToken<string>>()
            .AsNoTracking()
            .Where(token => token.UserId == user.Id && token.LoginProvider == LoginProvider && token.Name == TotpStepTokenName)
            .Select(token => token.Value)
            .FirstOrDefaultAsync(cancellationToken);

        if (current is null)
        {
            var inserted = await Context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO AspNetUserTokens (UserId, LoginProvider, Name, Value)
                SELECT {user.Id}, {LoginProvider}, {TotpStepTokenName}, {step.ToString()}
                WHERE NOT EXISTS (
                    SELECT 1 FROM AspNetUserTokens
                    WHERE UserId = {user.Id} AND LoginProvider = {LoginProvider} AND Name = {TotpStepTokenName})
                """,
                cancellationToken);
            return inserted == 1;
        }

        if (!long.TryParse(current, out var last) || step <= last)
        {
            return false;
        }

        var next = step.ToString();
        var updated = await Context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE AspNetUserTokens SET Value = {next}
            WHERE UserId = {user.Id} AND LoginProvider = {LoginProvider} AND Name = {TotpStepTokenName} AND Value = {current}
            """,
            cancellationToken);
        return updated == 1;
    }
}
