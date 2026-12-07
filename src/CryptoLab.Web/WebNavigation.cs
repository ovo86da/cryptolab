// Nombre de la sesión y enlaces al servidor de identidad (T18c).
// El ID token no trae el nombre: el menú muestra el del laboratorio cuando el sub coincide.
using System.Security.Claims;
using CryptoLab.Common;

namespace CryptoLab.Web;

/// <summary>Texto del usuario en la barra de la web con sesión.</summary>
/// <remarks>
/// El ID token solo trae <c>sub</c>. El contrato no incluye el scope <c>profile</c>, así que
/// no se pide un claim nuevo. Las cuatro personas del laboratorio tienen nombre en el seed
/// (RF-01). Cualquier otro sujeto se muestra tal cual: es el único identificador de la cookie.
/// </remarks>
public static class SessionDisplay
{
    /// <summary>Nombre visible, o el sujeto si no es una persona del laboratorio.</summary>
    public static string Name(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var subject = user.FindFirst(WebSession.SubjectClaim)?.Value;
        if (string.IsNullOrEmpty(subject))
        {
            return "";
        }

        foreach (var person in LabPeople.All)
        {
            if (person.Subject == subject)
            {
                return person.HolderName;
            }
        }

        return subject;
    }
}

/// <summary>Páginas del servidor de identidad a las que lleva la web.</summary>
/// <remarks>
/// El origen es el puerto fijo del contrato (<c>https://localhost:7101</c>). No se arma
/// con el Host de la petición: un Host falso mandaría el alta o las passkeys a otro sitio.
/// </remarks>
public static class IdentityLinks
{
    /// <summary>Origen del servidor de identidad.</summary>
    public const string Origin = "https://localhost:7101";

    /// <summary>Alta de cuenta.</summary>
    public const string Register = Origin + "/Account/Register";

    /// <summary>Lista de passkeys.</summary>
    public const string Passkeys = Origin + "/Account/Manage/Passkeys";

    /// <summary>Cambio de contraseña.</summary>
    public const string ChangePassword = Origin + "/Account/Manage/ChangePassword";

    /// <summary>Regeneración de los códigos de recuperación.</summary>
    public const string RecoveryCodes = Origin + "/Account/Manage/GenerateRecoveryCodes";

    /// <summary>Cierre de las demás sesiones.</summary>
    public const string Sessions = Origin + "/Account/Manage/CloseOtherSessions";
}
