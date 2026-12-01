// Resultado de un inicio que todavía no es una sesión: falta activar el TOTP (T07, RF-12).
using Microsoft.AspNetCore.Identity;

namespace CryptoLab.Identity;

/// <summary>La contraseña era correcta y la cuenta no tiene TOTP. No hay sesión.</summary>
public sealed class CryptoLabSignInResult : SignInResult
{
    private CryptoLabSignInResult()
    {
    }

    /// <summary>Hay que mostrar la activación, no dar por iniciado el acceso.</summary>
    public bool RequiresTotpEnrollment { get; private set; }

    /// <summary>Único valor. No es <see cref="SignInResult.Success"/> ni un fallo de credencial.</summary>
    public static readonly CryptoLabSignInResult EnrollmentRequired = new() { RequiresTotpEnrollment = true };
}
