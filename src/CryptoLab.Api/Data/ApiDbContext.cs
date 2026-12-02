// Base de la API: cuentas, movimientos, transferencias, idempotencia y step-up (T13, T14, T15).
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Api.Data;

/// <summary>Cuentas y su historial. El esquema se crea con <c>EnsureCreated</c>, sin migraciones.</summary>
public sealed class ApiDbContext(DbContextOptions<ApiDbContext> options) : DbContext(options)
{
    /// <summary>Cuentas de todos los titulares. Cada consulta filtra por el <c>sub</c> del token.</summary>
    public DbSet<Account> Accounts => Set<Account>();

    /// <summary>Movimientos. No hay operación HTTP para cambiarlos (RS-30).</summary>
    public DbSet<Movement> Movements => Set<Movement>();

    /// <summary>Transferencias aceptadas. De aquí salen el límite diario y el umbral (RS-27, RS-28).</summary>
    public DbSet<Transfer> Transfers => Set<Transfer>();

    /// <summary>Claves de idempotencia ya resueltas (RS-29).</summary>
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    /// <summary>Una fila por titular. La transacción la actualiza antes de sumar las 24 horas (RS-28).</summary>
    public DbSet<OwnerLock> OwnerLocks => Set<OwnerLock>();

    /// <summary>Desafíos de step-up pendientes, ligados a la clave y al hash de la operación (RS-18).</summary>
    public DbSet<StepUpChallenge> StepUpChallenges => Set<StepUpChallenge>();

    /// <summary>Reautenticaciones ya usadas. La clave es el sujeto y el <c>auth_time</c> (RS-14).</summary>
    public DbSet<StepUpConsumption> StepUpConsumptions => Set<StepUpConsumption>();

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
            entity.Property(account => account.HolderName).IsRequired().HasMaxLength(Account.HolderNameMaxLength);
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

        modelBuilder.Entity<Transfer>(entity =>
        {
            entity.HasKey(transfer => transfer.Id);
            entity.Property(transfer => transfer.OwnerSubject).IsRequired().HasMaxLength(450);
            entity.Property(transfer => transfer.Kind).IsRequired().HasMaxLength(16);
            entity.Property(transfer => transfer.CreatedAt)
                .HasConversion(
                    value => value.ToUnixTimeMilliseconds(),
                    value => DateTimeOffset.FromUnixTimeMilliseconds(value));
            // La suma de la ventana filtra por titular y fecha (RS-27).
            entity.HasIndex(transfer => new { transfer.OwnerSubject, transfer.CreatedAt });
        });

        modelBuilder.Entity<IdempotencyRecord>(entity =>
        {
            entity.HasKey(record => record.Id);
            entity.Property(record => record.OwnerSubject).IsRequired().HasMaxLength(450);
            entity.Property(record => record.RequestHash).IsRequired().HasMaxLength(32);
            entity.Property(record => record.ContentType).IsRequired().HasMaxLength(64);
            entity.Property(record => record.ResponseJson).IsRequired();
            entity.Property(record => record.CreatedAt)
                .HasConversion(
                    value => value.ToUnixTimeMilliseconds(),
                    value => DateTimeOffset.FromUnixTimeMilliseconds(value));
            // La misma clave de otro usuario es otra fila (US-20 ❌5).
            entity.HasIndex(record => new { record.OwnerSubject, record.Key }).IsUnique();
        });

        modelBuilder.Entity<OwnerLock>(entity =>
        {
            entity.HasKey(row => row.Subject);
            entity.Property(row => row.Subject).HasMaxLength(450);
        });

        modelBuilder.Entity<StepUpChallenge>(entity =>
        {
            entity.HasKey(row => row.Id);
            entity.Property(row => row.OwnerSubject).IsRequired().HasMaxLength(450);
            entity.Property(row => row.RequestHash).IsRequired().HasMaxLength(32);
            entity.Property(row => row.CreatedAt)
                .HasConversion(
                    value => value.ToUnixTimeMilliseconds(),
                    value => DateTimeOffset.FromUnixTimeMilliseconds(value));
            // La misma clave con otro monto es otro desafío (US-19 ❌6).
            entity.HasIndex(row => new { row.OwnerSubject, row.Key, row.RequestHash }).IsUnique();
        });

        modelBuilder.Entity<StepUpConsumption>(entity =>
        {
            // En un motor con bloqueo por fila, dos transacciones pueden leer "no usada"
            // antes de que ninguna inserte. La clave única deja pasar una sola (US-19 ❌11).
            // SQLite, con BEGIN IMMEDIATE, ya serializa toda la base: el índice igual se declara.
            entity.HasKey(row => new { row.OwnerSubject, row.AuthTimeUnixSeconds });
            entity.Property(row => row.OwnerSubject).HasMaxLength(450);
        });
    }
}
