// Challenges de passkey ya usados en un inicio de sesión (T08, US-02 ❌8).
using System.Buffers.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace CryptoLab.Identity;

/// <summary>
/// Anota el challenge que ya abrió sesión y rechaza el mismo si vuelve.
/// </summary>
/// <remarks>
/// <para>
/// RS-12: cada challenge sirve una sola vez. Identity lo guarda solo dentro de la cookie
/// de estado y <c>SignOutAsync</c> no invalida el ticket ya emitido. Con <c>signCount</c>
/// 0 el contador tampoco frena el replay (US-02 ❌8).
/// </para>
/// <para>
/// En este proceso basta <see cref="IMemoryCache"/>. En producción el registro tiene que
/// vivir en una caché distribuida: otra instancia del servidor aceptaría el mismo challenge.
/// </para>
/// <para>
/// El vencimiento es <see cref="IdentityPasskeyOptions.AuthenticatorTimeout"/>, la vida de
/// la ceremonia: 5 minutos por defecto, el mismo plazo que Identity pone en la cookie de
/// estado (<c>Identity.TwoFactorUserId</c>, .NET 10). Pasado ese tiempo la cookie tampoco
/// autentica, así que la entrada no necesita vivir más.
/// </para>
/// </remarks>
public sealed class ConsumedPasskeyChallenges
{
    private readonly IMemoryCache _cache;

    private readonly IOptions<IdentityPasskeyOptions> _options;

    private readonly Lock _gate = new();

    /// <summary>Crea el registro sobre la caché en memoria del proceso.</summary>
    public ConsumedPasskeyChallenges(IMemoryCache cache, IOptions<IdentityPasskeyOptions> options)
    {
        _cache = cache;
        _options = options;
    }

    /// <summary>
    /// True si este challenge ya se usó para entrar. Una credencial que no se puede leer
    /// no cuenta como replay: la deja fallar el handler.
    /// </summary>
    public bool WasUsed(string credentialJson)
    {
        if (!TryReadKey(credentialJson, out var key))
        {
            return false;
        }

        lock (_gate)
        {
            return _cache.TryGetValue(key, out _);
        }
    }

    /// <summary>
    /// Anota el challenge. Sin esta llamada el replay con la cookie de estado vuelve a entrar
    /// (US-02 ❌8).
    /// </summary>
    public void Remember(string credentialJson)
    {
        if (!TryReadKey(credentialJson, out var key))
        {
            return;
        }

        // Absoluto, no deslizante: repetir el challenge no alarga la vida de la ceremonia.
        var lifetime = _options.Value.AuthenticatorTimeout;
        lock (_gate)
        {
            _cache.Set(key, Array.Empty<byte>(), lifetime);
        }
    }

    /// <summary>
    /// Clave estable: los bytes del challenge, no el JSON. El mismo challenge con otro
    /// relleno de base64url sigue siendo el mismo.
    /// </summary>
    private static bool TryReadKey(string credentialJson, out string key)
    {
        key = "";
        try
        {
            using var assertion = JsonDocument.Parse(credentialJson);
            if (!assertion.RootElement.TryGetProperty("response", out var response)
                || !response.TryGetProperty("clientDataJSON", out var clientDataElement))
            {
                return false;
            }

            if (!TryDecode(clientDataElement.GetString(), out var clientDataBytes))
            {
                return false;
            }

            using var clientData = JsonDocument.Parse(clientDataBytes);
            if (!clientData.RootElement.TryGetProperty("challenge", out var challengeElement)
                || !TryDecode(challengeElement.GetString(), out var challengeBytes)
                || challengeBytes.Length == 0)
            {
                return false;
            }

            key = "passkey-challenge:" + Convert.ToHexString(challengeBytes);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryDecode(string? encoded, out byte[] value)
    {
        value = [];
        if (string.IsNullOrEmpty(encoded))
        {
            return false;
        }

        var buffer = new byte[encoded.Length];
        if (!Base64Url.TryDecodeFromChars(encoded, buffer, out var written))
        {
            return false;
        }

        value = buffer[..written];
        return true;
    }
}
