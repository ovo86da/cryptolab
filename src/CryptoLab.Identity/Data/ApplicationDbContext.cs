// Base del servidor de identidad: usuarios, OpenIddict, la clave de datos del TOTP,
// la reautenticación de un solo uso y la auditoría de solo inserción (T05, T07, T09, T11).
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using CryptoLab.Identity;

namespace CryptoLab.Identity.Data;

/// <summary>Usuarios, passkeys, tokens de OpenIddict y el sobre de la clave de datos TOTP.</summary>
public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : IdentityDbContext<ApplicationUser>(options)
{
    /// <summary>Clave de datos envuelta con la que se cifran las semillas TOTP (RS-07).</summary>
    public DbSet<TotpDataKey> TotpDataKeys => Set<TotpDataKey>();

    /// <summary>Reautenticaciones de un solo uso, ligadas a la sesión y a la acción (RS-14).</summary>
    public DbSet<ReauthenticationGrant> ReauthenticationGrants => Set<ReauthenticationGrant>();

    /// <summary>Auditoría de identidad. La aplicación solo inserta (RS-38).</summary>
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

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
            entity.Property(grant => grant.SessionId).IsRequired().HasMaxLength(64);
            entity.Property(grant => grant.Action).IsRequired().HasMaxLength(64);
            entity.HasIndex(grant => grant.UserId);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(grant => grant.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<AuditEvent>(entity =>
        {
            entity.HasKey(audit => audit.Id);
            entity.Property(audit => audit.EventType).IsRequired().HasMaxLength(64);
            entity.Property(audit => audit.Result).IsRequired().HasMaxLength(16);
            entity.Property(audit => audit.CorrelationId).IsRequired().HasMaxLength(128);
            entity.Property(audit => audit.UserId).HasMaxLength(450);
            entity.Property(audit => audit.Subject).HasMaxLength(40);
            entity.Property(audit => audit.IpAddress).HasMaxLength(64);
            entity.Property(audit => audit.UserAgent).HasMaxLength(SecurityAudit.UserAgentMaxLength);
            entity.Property(audit => audit.Method).HasMaxLength(32);
            entity.Property(audit => audit.Action).HasMaxLength(64);
            entity.Property(audit => audit.Cause).HasMaxLength(32);
            entity.Property(audit => audit.CredentialIdPrefix).HasMaxLength(SecurityAudit.CredentialIdPrefixLength);
            // Sin FK a usuarios: un evento sobrevive si la cuenta se borra, y el usuario
            // desconocido no tiene fila. Los triggers rechazan UPDATE y DELETE (RS-38).
            entity.ToTable("AuditEvents", table =>
            {
                table.HasTrigger("AuditEvents_NoUpdate");
                table.HasTrigger("AuditEvents_NoDelete");
            });
        });
    }

    /// <inheritdoc />
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RejectAuditMutation();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc />
    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        RejectAuditMutation();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// La auditoría no se edita ni se borra desde el contexto (RS-38, US-23 ❌3).
    /// Un <c>ExecuteUpdate</c> no pasa por aquí: lo frenan los triggers de la tabla.
    /// </summary>
    private void RejectAuditMutation()
    {
        foreach (var entry in ChangeTracker.Entries<AuditEvent>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("La auditoría solo admite inserciones (RS-38).");
            }
        }
    }
}
