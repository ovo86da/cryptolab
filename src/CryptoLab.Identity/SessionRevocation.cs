// Revocación de sesiones del servidor de identidad (T10, RS-22, RS-23).
// Cada evento de RS-22 rota el sello y revoca los refresh tokens de todas las sesiones.
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Identity;
using OpenIddict.Abstractions;

namespace CryptoLab.Identity;

/// <summary>
/// Cierra sesiones cuando cambia una credencial o cuando el usuario cierra las demás.
/// </summary>
/// <remarks>
/// Agregar o quitar una passkey, cambiar la contraseña, regenerar los códigos y
/// "cerrar las demás" llaman a <see cref="RevokeOtherSessionsAsync"/>. Reconfigurar el TOTP
/// (T23) tiene que usar la primera; el restablecimiento de la contraseña (T22) y el comando
/// del instructor (T24), <see cref="RevokeAllSessionsAsync"/>. Esas acciones todavía no
/// existen (el restablecimiento de la plantilla se quitó en S01, H-08): si se implementan
/// sin esta clase, la otra sesión seguiría viva.
/// </remarks>
public sealed class SessionRevocation
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly IOpenIddictTokenManager _tokens;

    /// <summary>Crea el servicio con el sello de Identity y los tokens de OpenIddict.</summary>
    public SessionRevocation(
        UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn,
        IOpenIddictTokenManager tokens)
    {
        _users = users;
        _signIn = signIn;
        _tokens = tokens;
    }

    /// <summary>
    /// Cierra las demás sesiones del servidor de identidad y deja viva la actual.
    /// Revoca los refresh tokens de todas, también los de la actual.
    /// </summary>
    public async Task RevokeOtherSessionsAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        await RotateStampAndRevokeTokensAsync(user, cancellationToken);

        // Sin esta renovación, ValidationInterval = 0 echa a quien acaba de cambiar
        // la credencial en la petición siguiente (RS-22, POC 0001 S4).
        await _signIn.RefreshSignInAsync(user);
    }

    /// <summary>
    /// Cierra todas las sesiones, también la actual. No renueva la cookie.
    /// </summary>
    /// <remarks>
    /// El restablecimiento de la contraseña y el comando del instructor no conservan
    /// la sesión que pidió el cambio (RS-22).
    /// </remarks>
    public Task RevokeAllSessionsAsync(ApplicationUser user, CancellationToken cancellationToken = default) =>
        RotateStampAndRevokeTokensAsync(user, cancellationToken);

    private async Task RotateStampAndRevokeTokensAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);

        // Identity no rota el sello al agregar o quitar una passkey ni al regenerar
        // códigos. Sin esta llamada la otra cookie seguiría valiendo 30 minutos (RS-22).
        var rotated = await _users.UpdateSecurityStampAsync(user);
        if (!rotated.Succeeded)
        {
            throw new InvalidOperationException(string.Join(' ', rotated.Errors.Select(error => error.Code)));
        }

        var subject = await _users.GetUserIdAsync(user);

        // OpenIddict 7.10.0 no tiene sid: no se pueden dejar vivos los tokens de la
        // sesión actual. La web vuelve a /connect/authorize cuando falla la renovación
        // (RS-22, RS-23, ADR 0002).
        await _tokens.RevokeBySubjectAsync(subject, cancellationToken);
    }
}
