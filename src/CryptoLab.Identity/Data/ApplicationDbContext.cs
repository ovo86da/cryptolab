// Base del servidor de identidad: usuarios, OpenIddict y la clave de datos del TOTP (T05, T07).
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Identity.Data;

/// <summary>Usuarios, passkeys, tokens de OpenIddict y el sobre de la clave de datos TOTP.</summary>
public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : IdentityDbContext<ApplicationUser>(options)
{
    /// <summary>Clave de datos envuelta con la que se cifran las semillas TOTP (RS-07).</summary>
    public DbSet<TotpDataKey> TotpDataKeys => Set<TotpDataKey>();

    /// <summary>Modelo de Identity, el de OpenIddict y la clave de datos.</summary>
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.UseOpenIddict();
        builder.Entity<TotpDataKey>(entity =>
        {
            entity.HasKey(key => key.Version);
            entity.Property(key => key.WrappedKey).IsRequired();
        });
    }
}
