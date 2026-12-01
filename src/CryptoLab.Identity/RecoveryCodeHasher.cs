// Hash de los códigos de recuperación (T07, RS-09). En la base no queda el texto.
using System.Security.Cryptography;
using System.Text;

namespace CryptoLab.Identity;

/// <summary>HMAC-SHA256 de un código de recuperación, con sal y la clave de datos del TOTP.</summary>
/// <remarks>
/// NIST SP 800-63B-4 pide guardar los códigos de un solo uso con hash. Identity los guarda
/// en claro, separados por punto y coma. La clave del HMAC sale por HKDF de la clave de
/// datos del TOTP, no es la misma que abre el sobre AES-GCM de la semilla (RFC 5869).
/// Así un hash de la base no sirve para descifrar la semilla. La sal impide reutilizar
/// un hash entre códigos. El prefijo lleva la versión de la clave de datos.
/// </remarks>
public static class RecoveryCodeHasher
{
    private const string Prefix = "rc1";
    private const int SaltBytes = 16;
    private const int Version = 1;

    /// <summary>Hash nuevo. El texto del código no se puede recuperar.</summary>
    public static string Hash(byte[] dataKey, string code)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var mac = Mac(dataKey, salt, code);
        return $"{Prefix}:{Version}:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(mac)}";
    }

    /// <summary>Compara en tiempo constante. Un formato desconocido no coincide.</summary>
    public static bool Matches(byte[] dataKey, string stored, string code)
    {
        var parts = stored.Split(':');
        if (parts.Length != 4 || parts[0] != Prefix || parts[1] != Version.ToString())
        {
            return false;
        }

        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        var actual = Mac(dataKey, salt, code);
        return actual.Length == expected.Length && CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static byte[] Mac(byte[] dataKey, byte[] salt, string code)
    {
        var body = Encoding.UTF8.GetBytes(code);
        var message = new byte[salt.Length + body.Length];
        salt.CopyTo(message, 0);
        body.CopyTo(message, salt.Length);
        return HMACSHA256.HashData(MacKey(dataKey), message);
    }

    /// <summary>Subclave del HMAC. No es la clave AES-GCM de la semilla.</summary>
    private static byte[] MacKey(byte[] dataKey) =>
        HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            dataKey,
            outputLength: 32,
            info: Encoding.UTF8.GetBytes("CryptoLab.RecoveryCode|1"));
}
