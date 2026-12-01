// Base del servidor de identidad: usuarios de Identity y tablas de OpenIddict (T05).
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Identity.Data;

/// <summary>Usuarios, passkeys y las tablas de autorizaciones y tokens de OpenIddict.</summary>
public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : IdentityDbContext<ApplicationUser>(options)
{
    /// <summary>Modelo de Identity más el de OpenIddict.</summary>
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.UseOpenIddict();
    }
}
