// Bloqueo progresivo de la cuenta (T06, RS-04). El contador vive en el usuario y
// el reloj es el inyectado, para que las pruebas no esperen el minuto real.
using CryptoLab.Common;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CryptoLab.Identity;

/// <summary>
/// <see cref="UserManager{TUser}"/> de CryptoLab. Alarga el bloqueo según cuántas
/// veces se bloqueó la cuenta desde el último inicio exitoso.
/// </summary>
/// <remarks>
/// Identity usa un bloqueo fijo de 5 minutos (<c>AccessFailedAsync</c> suma
/// <c>DefaultLockoutTimeSpan</c> a <c>DateTimeOffset.UtcNow</c>). Con 5 fallos eso
/// deja unos 1.440 intentos al día (RS-04). Aquí las duraciones salen de la
/// configuración: 1, 5, 15 y 60 minutos (pregunta 6).
/// Quien conoce el correo puede bloquear la cuenta a propósito. Es el costo de
/// contar los fallos; un banco lo mitigaría con CAPTCHA o reputación de IP (RS-59).
/// Cualquier fallo de credencial (contraseña, TOTP, código de recuperación,
/// reautenticación) tiene que pasar por <see cref="AccessFailedAsync"/>: es el
/// único contador. El inicio con TOTP lo hace Identity; la activación del TOTP
/// lo llama la página (T07). La reautenticación también (T09, RS-15). El segundo factor
/// del restablecimiento todavía no existe.
/// </remarks>
public sealed class CryptoLabUserManager : UserManager<ApplicationUser>
{
    private readonly TimeProvider _time;
    private readonly IOptions<CryptoLabOptions> _lab;

    /// <summary>Crea el manager. <paramref name="time"/> también lo usan las pruebas.</summary>
    public CryptoLabUserManager(
        IUserStore<ApplicationUser> store,
        IOptions<IdentityOptions> optionsAccessor,
        IPasswordHasher<ApplicationUser> passwordHasher,
        IEnumerable<IUserValidator<ApplicationUser>> userValidators,
        IEnumerable<IPasswordValidator<ApplicationUser>> passwordValidators,
        ILookupNormalizer keyNormalizer,
        IdentityErrorDescriber errors,
        IServiceProvider services,
        ILogger<UserManager<ApplicationUser>> logger,
        TimeProvider time,
        IOptions<CryptoLabOptions> lab)
        : base(
            store,
            optionsAccessor,
            passwordHasher,
            userValidators,
            passwordValidators,
            keyNormalizer,
            errors,
            services,
            logger)
    {
        _time = time;
        _lab = lab;
    }

    /// <summary>
    /// Un fallo más. Al llegar al límite, bloquea con la duración que toca y pone el
    /// contador de intentos a cero, sin olvidar cuántas veces se bloqueó.
    /// </summary>
    public override async Task<IdentityResult> AccessFailedAsync(ApplicationUser user)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        var store = LockoutStore();

        var count = await store.IncrementAccessFailedCountAsync(user, CancellationToken);
        if (count < Options.Lockout.MaxFailedAccessAttempts)
        {
            return await UpdateUserAsync(user);
        }

        user.LockoutCount++;
        var until = _time.GetUtcNow().AddMinutes(DurationMinutes(user.LockoutCount));
        await store.SetLockoutEndDateAsync(user, until, CancellationToken);
        await store.ResetAccessFailedCountAsync(user, CancellationToken);
        return await UpdateUserAsync(user);
    }

    /// <summary>
    /// Compara el fin del bloqueo con el reloj inyectado, no con <c>DateTimeOffset.UtcNow</c>.
    /// </summary>
    /// <remarks>
    /// Si se usara el reloj del sistema, una prueba no podría adelantar el bloqueo sin
    /// esperar de verdad (RNF-09). El signo es el de Identity: en el instante exacto
    /// del fin, la cuenta sigue bloqueada.
    /// </remarks>
    public override async Task<bool> IsLockedOutAsync(ApplicationUser user)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        var store = LockoutStore();
        if (!await store.GetLockoutEnabledAsync(user, CancellationToken))
        {
            return false;
        }

        var lockoutEnd = await store.GetLockoutEndDateAsync(user, CancellationToken);
        return lockoutEnd >= _time.GetUtcNow();
    }

    /// <summary>Vuelve a cero el contador de bloqueos. Lo llama el inicio de sesión exitoso.</summary>
    public async Task<IdentityResult> ResetLockoutCountAsync(ApplicationUser user)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        if (user.LockoutCount == 0)
        {
            return IdentityResult.Success;
        }

        user.LockoutCount = 0;
        return await UpdateUserAsync(user);
    }

    private int DurationMinutes(int lockoutCount)
    {
        var steps = _lab.Value.LockoutMinutes;
        if (steps.Length == 0)
        {
            throw new InvalidOperationException("No están las duraciones del bloqueo.");
        }

        var index = Math.Min(lockoutCount, steps.Length) - 1;
        return steps[index];
    }

    private IUserLockoutStore<ApplicationUser> LockoutStore() =>
        Store as IUserLockoutStore<ApplicationUser>
        ?? throw new NotSupportedException("El almacén de usuarios no soporta el bloqueo.");
}
