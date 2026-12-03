// Tickets de la BFF solo en memoria: el navegador recibe la clave, no los tokens (T17).
using CryptoLab.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace CryptoLab.Web;

/// <summary>
/// Guarda el ticket de la sesión en memoria, con el usuario y el <c>sid</c> dentro (RS-19).
/// </summary>
/// <remarks>
/// Reiniciar la web vacía el almacén y cierra todas sus sesiones. Los tokens no se escriben
/// en disco (RS-19, RS-57). Al cerrar sesión se borra la entrada: una cookie copiada antes
/// ya no resuelve (US-12 ❌4).
/// </remarks>
public sealed class MemoryTicketStore(
    IMemoryCache cache,
    IOptions<CryptoLabOptions> options,
    TimeProvider time) : ITicketStore
{
    private const string Prefix = "cryptolab-web-ticket:";

    /// <inheritdoc />
    public Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        var key = Guid.NewGuid().ToString("N");
        Write(key, ticket);
        return Task.FromResult(key);
    }

    /// <inheritdoc />
    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        Write(key, ticket);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        if (!cache.TryGetValue(Prefix + key, out StoredTicket? stored) || stored is null)
        {
            return Task.FromResult<AuthenticationTicket?>(null);
        }

        // El caché mide su propio vencimiento con el reloj del sistema. El tope de la
        // sesión usa TimeProvider, el mismo reloj que la cookie (RS-19).
        if (stored.ExpiresAt is { } expires && time.GetUtcNow() >= expires)
        {
            cache.Remove(Prefix + key);
            return Task.FromResult<AuthenticationTicket?>(null);
        }

        return Task.FromResult<AuthenticationTicket?>(stored.Ticket);
    }

    /// <inheritdoc />
    public Task RemoveAsync(string key)
    {
        cache.Remove(Prefix + key);
        return Task.CompletedTask;
    }

    private void Write(string key, AuthenticationTicket ticket)
    {
        DateTimeOffset? expiresAt = null;
        var authTime = WebSession.ReadAuthTime(ticket.Principal);
        if (authTime is not null)
        {
            // Aunque la cookie se deslice, la entrada no pasa del tope de auth_time (RS-19).
            expiresAt = DateTimeOffset.FromUnixTimeSeconds(authTime.Value)
                .AddHours(options.Value.SessionAbsoluteHours);
        }

        cache.Set(
            Prefix + key,
            new StoredTicket(ticket, expiresAt),
            new MemoryCacheEntryOptions
            {
                // Si nadie vuelve, el proceso no retiene el ticket para siempre.
                // No es el tope: ese lo aplica RetrieveAsync con TimeProvider.
                SlidingExpiration = TimeSpan.FromHours(options.Value.SessionAbsoluteHours),
            });
    }

    private sealed record StoredTicket(AuthenticationTicket Ticket, DateTimeOffset? ExpiresAt);
}
