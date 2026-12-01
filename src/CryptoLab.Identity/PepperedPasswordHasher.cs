// Envoltorio del pepper (T06, RS-02 y RS-03): cifra con AES-GCM el hash de Identity.
// El dato asociado ata el cifrado a la fila y a la versión de la clave.
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;

namespace CryptoLab.Identity;

/// <summary>Claves del pepper por versión. La versión vigente es la que cifra los hashes nuevos.</summary>
/// <remarks>
/// El pepper cifra el hash en vez de entrar en el KDF, para poder rotarlo sin el usuario
/// (Dropbox, 2016, "How Dropbox securely stores your passwords"; RS-03). La clave no se
/// registra: robar el log no debe equivaler a robar <c>pepper.key</c> (RS-39).
/// </remarks>
public sealed class PepperKeyRing
{
    private readonly Dictionary<int, byte[]> _keys;

    /// <summary>
    /// Crea el anillo. El diccionario se copia; los arreglos de bytes de cada versión no.
    /// </summary>
    public PepperKeyRing(int currentVersion, IReadOnlyDictionary<int, byte[]> keys)
    {
        CurrentVersion = currentVersion;
        _keys = new Dictionary<int, byte[]>(keys);
    }

    /// <summary>Versión con la que se cifran los hashes nuevos.</summary>
    public int CurrentVersion { get; }

    /// <summary>
    /// Anillo de una sola versión, la del archivo <c>pepper.key</c> que cargó el arranque.
    /// La rotación a más versiones llega con el comando correspondiente.
    /// </summary>
    public static PepperKeyRing FromCurrentKey(byte[] key) =>
        new(1, new Dictionary<int, byte[]> { [1] = key });

    /// <summary>Clave de esa versión.</summary>
    public byte[] GetKey(int version) =>
        _keys.TryGetValue(version, out var key)
            ? key
            : throw new KeyNotFoundException($"No está la versión {version} del pepper.");

    /// <summary>Si esa versión está en el anillo.</summary>
    public bool HasKey(int version) => _keys.ContainsKey(version);
}

/// <summary>
/// Cifra el hash de Identity con AES-GCM. El valor guardado no es un hash PBKDF2.
/// </summary>
/// <remarks>
/// Formato: <c>pep1:&lt;versión&gt;:&lt;base64(nonce || tag || cifrado)&gt;</c>.
/// Nonce de 96 bits y tag de 128 bits (NIST SP 800-38D §8.2). El dato asociado es
/// <c>id|versión</c>: un hash copiado a otra fila no descifra, y cambiar el número
/// de versión guardado tampoco (RS-03, POC 0001 comprobación 7).
/// </remarks>
public sealed class PepperedPasswordHasher<TUser>(IPasswordHasher<TUser> inner, PepperKeyRing keyRing) : IPasswordHasher<TUser>
    where TUser : IdentityUser
{
    private const string Prefix = "pep1";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    /// <summary>Hashea con Identity y cifra el resultado con la versión vigente del pepper.</summary>
    public string HashPassword(TUser user, string password)
    {
        RequireUserId(user);
        var innerHash = inner.HashPassword(user, password);
        return Protect(user, innerHash, keyRing.CurrentVersion);
    }

    /// <summary>
    /// Descarta el cifrado y verifica el hash interno. Pide recalcular si faltan iteraciones
    /// o si el pepper ya no es el vigente, para que <c>UserManager</c> lo vuelva a guardar.
    /// </summary>
    public PasswordVerificationResult VerifyHashedPassword(TUser user, string hashedPassword, string providedPassword)
    {
        RequireUserId(user);
        if (!TryUnprotect(user, hashedPassword, out var innerHash, out var version))
        {
            // Otro usuario, versión que no existe o cifrado alterado: no se distingue el motivo (US-22 ❌8).
            return PasswordVerificationResult.Failed;
        }

        var result = inner.VerifyHashedPassword(user, innerHash, providedPassword);
        if (result == PasswordVerificationResult.Success && version != keyRing.CurrentVersion)
        {
            return PasswordVerificationResult.SuccessRehashNeeded;
        }

        return result;
    }

    private string Protect(TUser user, string innerHash, int version)
    {
        var plaintext = Encoding.UTF8.GetBytes(innerHash);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var ciphertext = new byte[plaintext.Length];

        using var aes = new AesGcm(keyRing.GetKey(version), TagSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, AssociatedData(user, version));

        return $"{Prefix}:{version}:{Convert.ToBase64String([.. nonce, .. tag, .. ciphertext])}";
    }

    private bool TryUnprotect(TUser user, string stored, out string innerHash, out int version)
    {
        innerHash = "";
        version = 0;

        var parts = stored.Split(':');
        if (parts.Length != 3 || parts[0] != Prefix || !int.TryParse(parts[1], out version) || !keyRing.HasKey(version))
        {
            return false;
        }

        byte[] blob;
        try
        {
            blob = Convert.FromBase64String(parts[2]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (blob.Length < NonceSize + TagSize)
        {
            return false;
        }

        var plaintext = new byte[blob.Length - NonceSize - TagSize];
        try
        {
            using var aes = new AesGcm(keyRing.GetKey(version), TagSize);
            aes.Decrypt(
                blob.AsSpan(0, NonceSize),
                blob.AsSpan(NonceSize + TagSize),
                blob.AsSpan(NonceSize, TagSize),
                plaintext,
                AssociatedData(user, version));
        }
        catch (AuthenticationTagMismatchException)
        {
            return false;
        }

        innerHash = Encoding.UTF8.GetString(plaintext);
        return true;
    }

    private static byte[] AssociatedData(TUser user, int version) =>
        Encoding.UTF8.GetBytes($"{user.Id}|{version}");

    private static void RequireUserId(TUser user)
    {
        // Sin id, el dato asociado sería el mismo para todas las filas y copiar el hash serviría (RS-03).
        if (string.IsNullOrEmpty(user.Id))
        {
            throw new InvalidOperationException("El hash de la contraseña necesita el id del usuario.");
        }
    }
}
