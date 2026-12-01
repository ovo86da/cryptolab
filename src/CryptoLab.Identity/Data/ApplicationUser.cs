// Usuario del servidor de identidad. El contador alarga el siguiente bloqueo (RS-04, T06).
using Microsoft.AspNetCore.Identity;

namespace CryptoLab.Identity.Data;

/// <summary>Usuario de Identity. <see cref="LockoutCount"/> no es un campo de la plantilla.</summary>
public class ApplicationUser : IdentityUser
{
    /// <summary>
    /// Cuántas veces se bloqueó la cuenta desde el último inicio exitoso.
    /// La duración del bloqueo crece con este número (pregunta 6, RS-04).
    /// </summary>
    public int LockoutCount { get; set; }
}

