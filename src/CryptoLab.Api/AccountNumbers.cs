// Números de cuenta de la API (RF-24, T13). No identifican al titular: eso lo hace el sub del token.
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace CryptoLab.Api;

/// <summary>Número ficticio de 10 dígitos, no secuencial (RF-24).</summary>
/// <remarks>
/// No es un control de seguridad: quien adivine un número no ve la cuenta (RS-50, RS-30).
/// Por eso el sesgo de <c>módulo 10^10</c> sobre 64 bits no importa; un contador sí
/// dejaría <c>…0001</c>, <c>…0002</c> y la demostración dejaría de cumplir RF-24.
/// </remarks>
public static class AccountNumbers
{
    /// <summary>Cantidad de dígitos. El contrato (<c>AccountNumber</c>) exige <c>^[0-9]{10}$</c>.</summary>
    public const int DigitCount = 10;

    private const ulong Modulus = 10_000_000_000UL;

    /// <summary>Genera un número de <see cref="DigitCount"/> dígitos, con ceros a la izquierda si hace falta.</summary>
    public static string Create()
    {
        Span<byte> buffer = stackalloc byte[8];
        RandomNumberGenerator.Fill(buffer);
        var value = BinaryPrimitives.ReadUInt64LittleEndian(buffer) % Modulus;
        return value.ToString("D" + DigitCount, CultureInfo.InvariantCulture);
    }
}
