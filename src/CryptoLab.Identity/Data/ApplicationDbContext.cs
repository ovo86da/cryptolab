// Base del servidor de identidad: usuarios, OpenIddict, la clave de datos del TOTP
// y la reautenticación de un solo uso (T05, T07, T09).
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Identity.Data;

/// <summary>Usuarios, passkeys, tokens de OpenIddict y el sobre de la clave de datos TOTP.</summary>
public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : IdentityDbContext<ApplicationUser>(options)
{
    /// <summary>Clave de datos envuelta con la que se cifran las semillas TOTP (RS-07).</summary>
    public DbSet<TotpDataKey> TotpDataKeys => Set<TotpDataKey>();

    /// <summary>Reautenticaciones de un solo uso para agregar o eliminar una passkey (RS-14).</summary>
    public DbSet<ReauthenticationGrant> ReauthenticationGrants => Set<ReauthenticationGrant>();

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
        builder.Entity<ReauthenticationGrant>(entity =>
        {
            entity.HasKey(grant => grant.Id);
            entity.Property(grant => grant.UserId).IsRequired().HasMaxLength(450);
            entity.HasIndex(grant => grant.UserId);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(grant => grant.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
