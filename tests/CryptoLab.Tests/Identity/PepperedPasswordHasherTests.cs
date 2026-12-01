// Pepper del hash de contraseñas (T06, RS-02, RS-03, US-22).
using System.Security.Cryptography;
using System.Text;
using CryptoLab.Identity;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CryptoLab.Tests.Identity;

public class PepperedPasswordHasherTests
{
    private const string Password = "Contraseña-de-prueba-1";

    private readonly PepperKeyRing _keys = new(1, new Dictionary<int, byte[]> { [1] = RandomNumberGenerator.GetBytes(32) });

    [Fact]
    public void Verify_With100kStoredAnd220kConfigured_ReturnsSuccessRehashNeeded()
    {
        // RS-02: un hash guardado con las 100.000 iteraciones de Identity tiene que
        // recalcularse cuando la configuración es la de OWASP (220.000).
        var user = User();
        var stored = Hasher(100_000).HashPassword(user, Password);

        Assert.Equal(
            PasswordVerificationResult.SuccessRehashNeeded,
            Hasher(220_000).VerifyHashedPassword(user, stored, Password));
        Assert.Equal(PasswordVerificationResult.Success, Hasher(100_000).VerifyHashedPassword(user, stored, Password));
    }

    [Fact]
    public void Verify_StoredVersionChanged_Fails()
    {
        // RS-03: la versión va en el dato asociado. Cambiar el número guardado, aunque
        // la clave de esa versión exista, no puede hacer válido el hash.
        var user = User();
        var stored = Hasher(220_000).HashPassword(user, Password);
        var keys = new PepperKeyRing(1, new Dictionary<int, byte[]>
        {
            [1] = _keys.GetKey(1),
            [2] = _keys.GetKey(1),
        });
        var tampered = stored.Replace("pep1:1:", "pep1:2:", StringComparison.Ordinal);

        Assert.Equal(PasswordVerificationResult.Failed, Hasher(220_000, keys).VerifyHashedPassword(user, tampered, Password));
    }

    [Fact]
    public void Verify_UnknownKeyVersion_FailsWithoutDetails()
    {
        // US-22 ❌8: el hash dice una versión que no está en el anillo. Se rechaza
        // la contraseña y no se explica qué versión falta ni se muestra la clave.
        var user = User();
        var stored = Hasher(220_000).HashPassword(user, Password);
        var unknown = stored.Replace("pep1:1:", "pep1:99:", StringComparison.Ordinal);

        var exception = Record.Exception(() =>
            Hasher(220_000).VerifyHashedPassword(user, unknown, Password));

        Assert.Null(exception);
        Assert.Equal(PasswordVerificationResult.Failed, Hasher(220_000).VerifyHashedPassword(user, unknown, Password));
        Assert.DoesNotContain("99", exception?.Message ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public void Hash_WithoutThePepperKey_IsNotAPbkdf2Hash()
    {
        // US-22 ❌2: sin la clave del pepper no hay un hash PBKDF2 sobre el que probar
        // un diccionario. El valor guardado no es el formato de Identity, y otra clave no lo abre.
        var user = User();
        var stored = Hasher(220_000).HashPassword(user, Password);
        var other = new PepperKeyRing(1, new Dictionary<int, byte[]> { [1] = RandomNumberGenerator.GetBytes(32) });

        Assert.StartsWith("pep1:1:", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("AQAAAA", stored, StringComparison.Ordinal);
        Assert.Equal(PasswordVerificationResult.Failed, Hasher(220_000, other).VerifyHashedPassword(user, stored, Password));
        Assert.ThrowsAny<FormatException>(() => Convert.FromBase64String(stored));
    }

    [Fact]
    public void Verify_HashCopiedToAnotherUser_Fails()
    {
        // US-22 ❌3: copiar el hash cifrado a la fila de otra persona no sirve, porque
        // el dato asociado es el id del usuario.
        var ana = User();
        var bruno = User();
        var stored = Hasher(220_000).HashPassword(ana, Password);

        Assert.Equal(PasswordVerificationResult.Success, Hasher(220_000).VerifyHashedPassword(ana, stored, Password));
        Assert.Equal(PasswordVerificationResult.Failed, Hasher(220_000).VerifyHashedPassword(bruno, stored, Password));
    }

    private PepperedPasswordHasher<ApplicationUser> Hasher(int iterations, PepperKeyRing? keys = null) =>
        new(
            new PasswordHasher<ApplicationUser>(Options.Create(new PasswordHasherOptions { IterationCount = iterations })),
            keys ?? _keys);

    private static ApplicationUser User() => new();

    [Fact]
    public void Hash_RoundTrip_KeepsIterationsInsideTheCiphertext()
    {
        // El PBKDF2 solo aparece después de descifrar con la clave y el id (RS-03).
        var user = User();
        var stored = Hasher(220_000).HashPassword(user, Password);

        Assert.Equal(220_000, InnerIterations(user.Id, stored, _keys.GetKey(1)));
    }

    private static int InnerIterations(string userId, string stored, byte[] key)
    {
        var blob = Convert.FromBase64String(stored.Split(':')[2]);
        var plaintext = new byte[blob.Length - 28];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(
            blob.AsSpan(0, 12),
            blob.AsSpan(28),
            blob.AsSpan(12, 16),
            plaintext,
            Encoding.UTF8.GetBytes($"{userId}|1"));
        var inner = Convert.FromBase64String(Encoding.UTF8.GetString(plaintext));
        Assert.Equal(0x01, inner[0]);
        return (inner[5] << 24) | (inner[6] << 16) | (inner[7] << 8) | inner[8];
    }
}
