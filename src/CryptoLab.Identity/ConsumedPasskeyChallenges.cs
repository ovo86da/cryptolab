// Challenges de passkey ya reservados. Los comparten el inicio y la reautenticación (T08, T09, US-02 ❌8).
using System.Buffers.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace CryptoLab.Identity;

/// <summary>
/// Reserva el challenge de la aserción antes de verificarlo y rechaza el mismo si vuelve.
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
/// La entrada vive lo que vive la cookie <c>__Host-cryptolab-idp-2fa</c>
/// (<see cref="IdentitySession.TwoFactorUserIdLifetime"/>, leído de las opciones de esa
/// cookie, no de <see cref="IdentityPasskeyOptions.AuthenticatorTimeout"/>). Si venciera
/// antes, el ticket todavía válido volvería a entrar. El vencimiento es absoluto.
/// </para>
/// </remarks>
public sealed class ConsumedPasskeyChallenges
{
    private readonly IMemoryCache _cache;

    private readonly IOptionsMonitor<CookieAuthenticationOptions> _cookies;

    private readonly Lock _gate = new();

    /// <summary>Crea el registro sobre la caché en memoria del proceso.</summary>
    public ConsumedPasskeyChallenges(IMemoryCache cache, IOptionsMonitor<CookieAuthenticationOptions> cookies)
    {
        _cache = cache;
        _cookies = cookies;
    }

    /// <summary>
    /// Reserva el challenge. Devuelve false si ya estaba. Una credencial que no se puede
    /// leer no se reserva: la deja fallar el handler.
    /// </summary>
    /// <remarks>
    /// Comprobar y anotar van en el mismo candado. Si no, varios replays a la vez pasan
    /// los dos (US-02 ❌8). No hay forma de soltar la reserva: un challenge fallido
    /// también se gastó.
    /// </remarks>
    public bool TryReserve(string credentialJson)
    {
        if (!TryReadKey(credentialJson, out var key))
        {
            return true;
        }

        // La vida sale de la cookie de estado. AuthenticatorTimeout es otra cifra y
        // puede vencer mientras el ticket, renovado, sigue sirviendo.
        var lifetime = _cookies.Get(IdentityConstants.TwoFactorUserIdScheme).ExpireTimeSpan;
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out _))
            {
                return false;
            }

            _cache.Set(key, Array.Empty<byte>(), lifetime);
            return true;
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
