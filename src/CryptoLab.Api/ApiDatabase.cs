// Base SQLite de la API (T13). El mismo archivo que borra "reset" en data/.
// En Development, y solo entonces, carga las cuentas del laboratorio (T12).
using CryptoLab.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Api;

/// <summary>Registra <see cref="ApiDbContext"/> y crea el esquema vacío al arrancar.</summary>
public static class ApiDatabase
{
    /// <summary>
    /// El contexto lee la cadena al usarse, no al registrarse. Así un arranque rechazado
    /// por la configuración no exige todavía la base (RNF-13).
    /// </summary>
    public static void Add(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddDbContext<ApiDbContext>((services, options) =>
        {
            var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("No está la cadena de conexión 'DefaultConnection'.");
            options.UseSqlite(connectionString);
        });
    }

    /// <summary>Crea el archivo y el esquema si no existen. Sin migraciones: no está aprobado dotnet-ef.</summary>
    public static void EnsureCreated(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var connectionString = app.Configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("No está la cadena de conexión 'DefaultConnection'.");
        var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (!string.IsNullOrEmpty(dataSource))
        {
            // SQLite no crea la carpeta. La ruta relativa se resuelve como en el servidor de identidad.
            var directory = Path.GetDirectoryName(Path.GetFullPath(dataSource));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        using var scope = app.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
        database.Database.EnsureCreated();
        // El mismo criterio que el servidor de identidad: Development y la clave de
        // appsettings.Development.json. Fuera de eso la base queda vacía (US-21 ❌6).
        DevelopmentSeed.EnsureAsync(scope.ServiceProvider, app.Environment, app.Configuration)
            .GetAwaiter()
            .GetResult();
    }
}
