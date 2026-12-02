// Base de la API: cuentas y movimientos (T13). Las transferencias llegan en T14.
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Api.Data;

/// <summary>Cuentas y su historial. El esquema se crea con <c>EnsureCreated</c>, sin migraciones.</summary>
public sealed class ApiDbContext(DbContextOptions<ApiDbContext> options) : DbContext(options)
{
    /// <summary>Cuentas de todos los titulares. Cada consulta filtra por el <c>sub</c> del token.</summary>
    public DbSet<Account> Accounts => Set<Account>();

    /// <summary>Movimientos. No hay operación HTTP para cambiarlos (RS-30).</summary>
    public DbSet<Movement> Movements => Set<Movement>();

    /// <summary>Índices y límites que salen del contrato.</summary>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<Account>(entity =>
        {
            entity.HasKey(account => account.Id);
            entity.Property(account => account.OwnerSubject).IsRequired().HasMaxLength(450);
            entity.Property(account => account.Number).IsRequired().HasMaxLength(AccountNumbers.DigitCount);
            entity.Property(account => account.Kind).IsRequired().HasMaxLength(16);
            entity.HasIndex(account => account.Number).IsUnique();
            entity.HasIndex(account => account.OwnerSubject);
            // El contrato pide diez dígitos. Un número más corto o con letras no entra (RF-24).
            // NOT GLOB '*[^0-9]*' exige que los diez caracteres sean dígitos (RF-24).
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Accounts_Number",
                $"length(\"Number\") = {AccountNumbers.DigitCount} AND \"Number\" NOT GLOB '*[^0-9]*'"));
        });

        modelBuilder.Entity<Movement>(entity =>
        {
            entity.HasKey(movement => movement.Id);
            // SQLite no ordena DateTimeOffset. En milisegundos UTC el más reciente queda primero (RF-30).
            entity.Property(movement => movement.OccurredAt)
                .HasConversion(
                    value => value.ToUnixTimeMilliseconds(),
                    value => DateTimeOffset.FromUnixTimeMilliseconds(value));
            entity.Property(movement => movement.Kind).IsRequired().HasMaxLength(16);
            entity.Property(movement => movement.CounterpartyMaskedHolder).IsRequired().HasMaxLength(64);
            entity.Property(movement => movement.CounterpartyAccountLast4).IsRequired().HasMaxLength(4);
            entity.Property(movement => movement.Description).HasMaxLength(Movement.DescriptionMaxLength);
            entity.HasIndex(movement => new { movement.AccountId, movement.OccurredAt });
            entity.HasOne<Account>()
                .WithMany()
                .HasForeignKey(movement => movement.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
