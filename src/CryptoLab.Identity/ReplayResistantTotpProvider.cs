// Valida el TOTP en los pasos −1, 0 y +1, y cada paso una sola vez (T07, RS-06, pregunta 14).
using System.Globalization;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Identity;

namespace CryptoLab.Identity;

/// <summary>Proveedor de TOTP de CryptoLab. Sustituye al de Identity, que acepta el mismo código unos 2,5 minutos.</summary>
/// <remarks>
/// Un código ya aceptado no vuelve a servir, ni uno de un paso anterior al último aceptado
/// (RS-06: un phishing con proxy no reutiliza el código capturado). El reloj es el
/// <see cref="TimeProvider"/> inyectado, para que las pruebas no esperen 30 segundos.
/// Un fallo de este método devuelve falso: quien inicia sesión llama después a
/// <c>AccessFailedAsync</c> (nota de T06, US-01 ❌6).
/// </remarks>
public sealed class ReplayResistantTotpProvider : IUserTwoFactorTokenProvider<ApplicationUser>
{
    /// <summary>Nombre con el que Identity busca este proveedor.</summary>
    public const string ProviderName = "CryptoLabTotp";

    private readonly TimeProvider _time;
    private readonly CryptoLabUserStore _store;

    /// <summary>Crea el proveedor. El almacén guarda el último paso aceptado.</summary>
    public ReplayResistantTotpProvider(TimeProvider time, IUserStore<ApplicationUser> store)
    {
        _time = time;
        _store = (CryptoLabUserStore)store;
    }

    /// <inheritdoc />
    public async Task<bool> CanGenerateTwoFactorTokenAsync(UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        var key = await manager.GetAuthenticatorKeyAsync(user);
        return !string.IsNullOrWhiteSpace(key);
    }

    /// <summary>No se envía un código: lo calcula la app autenticadora.</summary>
    public Task<string> GenerateAsync(string purpose, UserManager<ApplicationUser> manager, ApplicationUser user) =>
        Task.FromResult(string.Empty);

    /// <summary>Acepta el paso −1, 0 o +1 si todavía no se usó, y lo deja anotado.</summary>
    public async Task<bool> ValidateAsync(string purpose, string token, UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        if (token.Length != 6 || !IsSixDigits(token))
        {
            return false;
        }

        var key = await manager.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        var code = int.Parse(token, CultureInfo.InvariantCulture);
        var step = TotpCode.StepAt(_time.GetUtcNow());
        // Del más viejo al más nuevo: si dos pasos coincidieran, se consume el anterior
        // y el siguiente sigue disponible. No se acepta un paso ya usado ni uno previo.
        for (var delta = -1; delta <= 1; delta++)
        {
            var candidate = step + delta;
            if (candidate < 0)
            {
                continue;
            }

            var expected = TotpCode.Compute(key, (ulong)candidate);
            if (!SameCode(expected, code))
            {
                continue;
            }

            if (await _store.TryAdvanceTotpStepAsync(user, candidate, CancellationToken.None))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSixDigits(string token)
    {
        foreach (var character in token)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameCode(int expected, int provided)
    {
        // Tiempo constante: comparar dígito a dígito delataría cuántos coinciden
        // (CryptographicOperations.FixedTimeEquals; OWASP Authentication Cheat Sheet).
        Span<byte> left = stackalloc byte[4];
        Span<byte> right = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(left, expected);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(right, provided);
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(left, right);
    }
}
