// Política de contraseñas de RS-01 para toda contraseña que se fije: alta, cambio y
// AddPassword. Largo de 12 a 128 caracteres, sin reglas de composición y con una lista
// local de prohibidas (S04, H-21, US-08 ❌2).
using System.Globalization;
using System.Text;
using CryptoLab.Common;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CryptoLab.Identity;

/// <summary>Aplica el largo de RS-01 y la lista de prohibidas.</summary>
/// <remarks>
/// El largo se cuenta en caracteres Unicode (runas), como pide NIST SP 800-63B-4: Identity
/// cuenta unidades UTF-16, y una contraseña de 6 emojis le parecía de 12. No hay reglas de
/// composición (mayúscula, número, símbolo): NIST las desaconseja porque llevan a patrones
/// previsibles como "Password1!".
/// </remarks>
public sealed class PasswordPolicyValidator : IPasswordValidator<ApplicationUser>
{
    private readonly BannedPasswordList _banned;
    private readonly IOptions<CryptoLabOptions> _options;
    private readonly SpanishIdentityErrorDescriber _describer;

    /// <summary>Crea el validador con la lista local y los largos validados al arrancar.</summary>
    public PasswordPolicyValidator(
        BannedPasswordList banned,
        IOptions<CryptoLabOptions> options,
        SpanishIdentityErrorDescriber describer)
    {
        _banned = banned;
        _options = options;
        _describer = describer;
    }

    /// <inheritdoc />
    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user, string? password)
    {
        var describer = _describer;
        var options = _options.Value;
        var length = (password ?? "").EnumerateRunes().Count();

        if (length < options.PasswordMinLength)
        {
            return Task.FromResult(IdentityResult.Failed(describer.PasswordTooShort(options.PasswordMinLength)));
        }

        // El tope evita que cada intento mande a PBKDF2 un texto de megabytes (RS-01, RS-02).
        if (length > options.PasswordMaxLength)
        {
            return Task.FromResult(IdentityResult.Failed(describer.PasswordTooLong(options.PasswordMaxLength)));
        }

        if (_banned.Contains(password!))
        {
            return Task.FromResult(IdentityResult.Failed(describer.PasswordBanned()));
        }

        return Task.FromResult(IdentityResult.Success);
    }
}

/// <summary>Lista local de contraseñas prohibidas, dentro del ensamblado (RS-01).</summary>
/// <remarks>
/// No se consulta ningún servicio externo (RS-01; la demostración corre sin internet,
/// RNF-12). El archivo es <c>banned-passwords.txt</c>; si falta, el servidor no arranca con
/// una lista vacía: el constructor falla. La comparación no distingue mayúsculas ni formas
/// Unicode equivalentes (NFKC), para que "PASSWORD1234" no pase por tener otra forma.
/// </remarks>
public sealed class BannedPasswordList
{
    /// <summary>Nombre del recurso incrustado.</summary>
    public const string ResourceName = "CryptoLab.Identity.banned-passwords.txt";

    private readonly HashSet<string> _entries;

    /// <summary>Carga la lista del recurso incrustado.</summary>
    public BannedPasswordList()
    {
        using var stream = typeof(BannedPasswordList).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Falta la lista de contraseñas prohibidas ({ResourceName}, RS-01).");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        _entries = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            // Las líneas con # explican de dónde sale cada grupo.
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            _entries.Add(Normalize(line));
        }

        if (_entries.Count == 0)
        {
            throw new InvalidOperationException($"La lista de contraseñas prohibidas está vacía ({ResourceName}, RS-01).");
        }
    }

    /// <summary>Cantidad de entradas, para las pruebas.</summary>
    public int Count => _entries.Count;

    /// <summary>La contraseña está en la lista, sin distinguir mayúsculas.</summary>
    public bool Contains(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        return _entries.Contains(Normalize(password));
    }

    private static string Normalize(string value) =>
        value.Normalize(NormalizationForm.FormKC).ToLower(CultureInfo.InvariantCulture);
}
