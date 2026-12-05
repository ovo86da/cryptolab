// Mensajes de los errores de Identity en español (T18d). Los muestra el alta de cuenta
// cuando UserManager rechaza el correo o la contraseña.
using Microsoft.AspNetCore.Identity;

namespace CryptoLab.Identity;

/// <summary>Descripciones en español de los <see cref="IdentityError"/> que ve la persona.</summary>
/// <remarks>
/// Solo cambia <see cref="IdentityError.Description"/>; el <see cref="IdentityError.Code"/>
/// es el de Identity, y es lo que miran el código y las pruebas. Los mensajes no llevan
/// detalles internos (RS-56). Los errores que no están aquí usan el texto de Identity.
/// </remarks>
public sealed class SpanishIdentityErrorDescriber : IdentityErrorDescriber
{
    /// <inheritdoc />
    public override IdentityError DefaultError() =>
        Spanish(base.DefaultError(), "No se pudo completar la operación.");

    /// <inheritdoc />
    public override IdentityError ConcurrencyFailure() =>
        Spanish(base.ConcurrencyFailure(), "La cuenta cambió mientras tanto. Vuelve a intentarlo.");

    /// <inheritdoc />
    public override IdentityError InvalidToken() =>
        Spanish(base.InvalidToken(), "El enlace o el código no es válido.");

    /// <inheritdoc />
    public override IdentityError PasswordMismatch() =>
        Spanish(base.PasswordMismatch(), "La contraseña no es correcta.");

    /// <inheritdoc />
    public override IdentityError InvalidUserName(string? userName) =>
        Spanish(base.InvalidUserName(userName), "El correo no es válido.");

    /// <inheritdoc />
    public override IdentityError InvalidEmail(string? email) =>
        Spanish(base.InvalidEmail(email), "El correo no es válido.");

    // El texto de Identity repite el correo escrito; aquí no se copia lo que escribió la persona.
    /// <inheritdoc />
    public override IdentityError DuplicateUserName(string userName) =>
        Spanish(base.DuplicateUserName(userName), "Ese correo ya tiene una cuenta.");

    /// <inheritdoc />
    public override IdentityError DuplicateEmail(string email) =>
        Spanish(base.DuplicateEmail(email), "Ese correo ya tiene una cuenta.");

    /// <summary>La contraseña pasa del largo máximo de RS-01.</summary>
    public IdentityError PasswordTooLong(int length) => new()
    {
        Code = nameof(PasswordTooLong),
        Description = $"La contraseña puede tener hasta {length} caracteres.",
    };

    /// <summary>La contraseña está en la lista local de prohibidas de RS-01.</summary>
    public IdentityError PasswordBanned() => new()
    {
        Code = nameof(PasswordBanned),
        Description = "Esa contraseña es de las más usadas y se adivina fácil. Elige otra.",
    };

    /// <inheritdoc />
    public override IdentityError PasswordTooShort(int length) =>
        Spanish(base.PasswordTooShort(length), $"La contraseña debe tener al menos {length} caracteres.");

    /// <inheritdoc />
    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
        Spanish(base.PasswordRequiresUniqueChars(uniqueChars), $"La contraseña debe tener al menos {uniqueChars} caracteres distintos.");

    /// <inheritdoc />
    public override IdentityError PasswordRequiresNonAlphanumeric() =>
        Spanish(base.PasswordRequiresNonAlphanumeric(), "La contraseña debe tener al menos un símbolo.");

    /// <inheritdoc />
    public override IdentityError PasswordRequiresDigit() =>
        Spanish(base.PasswordRequiresDigit(), "La contraseña debe tener al menos un número.");

    /// <inheritdoc />
    public override IdentityError PasswordRequiresLower() =>
        Spanish(base.PasswordRequiresLower(), "La contraseña debe tener al menos una minúscula.");

    /// <inheritdoc />
    public override IdentityError PasswordRequiresUpper() =>
        Spanish(base.PasswordRequiresUpper(), "La contraseña debe tener al menos una mayúscula.");

    private static IdentityError Spanish(IdentityError original, string description) =>
        new() { Code = original.Code, Description = description };
}
