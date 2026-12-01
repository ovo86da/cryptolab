// Código TOTP de 6 dígitos (T07, RS-06). El paso es de 30 segundos y el reloj es el inyectado.
using System.Globalization;
using System.Security.Cryptography;

namespace CryptoLab.Identity;

/// <summary>TOTP de RFC 6238 con HMAC-SHA1, el algoritmo de las apps autenticadoras.</summary>
/// <remarks>
/// El periodo es 30 segundos (RFC 6238 §5.2, X = 30). La ventana que acepta el servidor
/// es −1, 0 y +1, cada paso una sola vez: lo aplica
/// <see cref="ReplayResistantTotpProvider"/>, no este cálculo (pregunta 14, RS-06).
/// Identity 10.0 acepta ±2 (90 segundos) y no recuerda el paso
/// (<c>AuthenticatorTokenProvider.ValidateAsync</c>).
/// </remarks>
public static class TotpCode
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>Código de seis dígitos para ese paso, con ceros a la izquierda.</summary>
    public static string Format(int code) => code.ToString("D6", CultureInfo.InvariantCulture);

    /// <summary>Calcula el código del paso. <paramref name="base32Key"/> es la semilla en claro.</summary>
    public static int Compute(string base32Key, ulong step)
    {
        var key = DecodeBase32(base32Key);
        Span<byte> counter = stackalloc byte[8];
        // Entero de 8 bytes en orden de red, como RFC 4226 §5.3 y el proveedor de Identity.
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, (long)step);

        Span<byte> hash = stackalloc byte[HMACSHA1.HashSizeInBytes];
        HMACSHA1.TryHashData(key, counter, hash, out _);
        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24)
            | ((hash[offset + 1] & 0xff) << 16)
            | ((hash[offset + 2] & 0xff) << 8)
            | (hash[offset + 3] & 0xff);
        return binary % 1_000_000;
    }

    /// <summary>Paso de 30 segundos del instante. Lo usan el proveedor y las pruebas.</summary>
    public static long StepAt(DateTimeOffset instant) => instant.ToUnixTimeSeconds() / 30;

    private static byte[] DecodeBase32(string text)
    {
        var cleaned = text.Trim().TrimEnd('=').Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
        var output = new List<byte>(cleaned.Length * 5 / 8);
        var buffer = 0;
        var bits = 0;
        foreach (var character in cleaned)
        {
            var index = Base32Alphabet.IndexOf(character);
            if (index < 0)
            {
                continue;
            }

            buffer = (buffer << 5) | index;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                output.Add((byte)((buffer >> bits) & 0xff));
            }
        }

        return output.ToArray();
    }
}
