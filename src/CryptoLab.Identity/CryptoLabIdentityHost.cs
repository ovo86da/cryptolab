// Servidor de identidad de CryptoLab (ADR 0001). La plantilla es "blazor -au Individual"
// de .NET 10, como en la POC 0001. La sesión y el sello están en T04. OpenIddict
// (endpoints, cliente y tokens) está en T05. El hash, el pepper y el bloqueo están
// en T06. El TOTP, el sobre de la semilla y los códigos de recuperación están en T07.
// Las passkeys (UV, origin fijo y el tope de 10) están en T08. La reautenticación
// de un solo uso para agregar o eliminar una passkey está en T09. La revocación
// de sesiones y de los refresh tokens está en T10. La auditoría de solo inserción
// está en T11. El seed de desarrollo (ana, bruno, carla y dora) está en T12.
using CryptoLab.Common;
using CryptoLab.Identity.Components;
using CryptoLab.Identity.Components.Account;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CryptoLab.Identity;

/// <summary>Construye el servidor de identidad.</summary>
public static class CryptoLabIdentityHost
{
    /// <summary>
    /// Arma la aplicación. <paramref name="configure"/> lo usan las pruebas para cambiar
    /// la configuración antes de validar el arranque. <paramref name="configureServices"/>
    /// corre después de Identity: <c>AddSignInManager</c> vuelve a registrar con
    /// <c>Add</c> (no <c>TryAdd</c>) el handler de passkeys y el validador del sello.
    /// </summary>
    public static WebApplication Create(
        string[] args,
        Action<WebApplicationBuilder>? configure = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);

        // Si la prueba ya registró un TimeProvider, no se añade el del sistema: un segundo
        // registro sería el que se resuelve y el reloj de la prueba dejaría de valer.
        if (!builder.Services.Any(descriptor => descriptor.ServiceType == typeof(TimeProvider)))
        {
            builder.Services.AddSingleton(TimeProvider.System);
        }

        builder.AddCryptoLab(CryptoLabComponent.Identity);

        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();

        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddScoped<IdentityRedirectManager>();
        builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();

        builder.Services.AddAuthentication(options =>
            {
                options.DefaultScheme = IdentityConstants.ApplicationScheme;
                options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
            })
            .AddIdentityCookies();

        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("No está la cadena de conexión 'DefaultConnection'.");
        builder.Services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlite(connectionString));

        builder.Services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.SignIn.RequireConfirmedAccount = true;
                options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
                // Sin esto, una cuenta nueva no se puede bloquear (RS-04).
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts =
                    builder.Configuration.GetValue<int>("CryptoLab:LockoutFailureLimit");
                // RS-01: sin reglas de composición (NIST SP 800-63B-4 las desaconseja: llevan a
                // "Password1!"). El largo, en caracteres Unicode, y la lista prohibida los mide
                // PasswordPolicyValidator; Identity contaría unidades UTF-16.
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 1;
                options.Password.RequiredLength = 0;
                // El de Identity acepta el mismo código unos 2,5 minutos (RS-06).
                options.Tokens.AuthenticatorTokenProvider = ReplayResistantTotpProvider.ProviderName;
            })
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddUserManager<CryptoLabUserManager>()
            .AddSignInManager<CryptoLabSignInManager>()
            // El alta muestra estos mensajes a la persona: en español (T18d).
            .AddErrorDescriber<SpanishIdentityErrorDescriber>()
            // Cada contraseña que se fija pasa por aquí: alta, cambio y AddPassword (RS-01, H-21).
            .AddPasswordValidator<PasswordPolicyValidator>()
            .AddDefaultTokenProviders()
            .AddTokenProvider<ReplayResistantTotpProvider>(ReplayResistantTotpProvider.ProviderName);

        PasskeyOptions.Add(builder.Services);

        builder.Services.RemoveAll<IUserStore<ApplicationUser>>();
        builder.Services.AddSingleton<BannedPasswordList>();
        builder.Services.AddSingleton<SpanishIdentityErrorDescriber>();
        builder.Services.AddScoped<ReauthenticationGrantStore>();
        builder.Services.AddScoped<SessionRevocation>();
        builder.Services.AddScoped<SecurityAudit>();
        builder.Services.AddSingleton<TotpDataKeyRing>();
        builder.Services.AddScoped<TotpSeedProtector>();
        builder.Services.AddScoped<IUserStore<ApplicationUser>, CryptoLabUserStore>();

        // RS-02: 220.000, no las 100.000 que trae Identity. El arranque rechaza otro valor.
        builder.Services.Configure<PasswordHasherOptions>(options =>
        {
            options.IterationCount = builder.Configuration.GetValue<int>("CryptoLab:PasswordIterationCount");
        });
        builder.Services.RemoveAll<IPasswordHasher<ApplicationUser>>();
        builder.Services.AddScoped<PasswordHasher<ApplicationUser>>();
        builder.Services.AddScoped<IPasswordHasher<ApplicationUser>>(services =>
        {
            var holder = services.GetRequiredService<LabKeyHolder>();
            var pepper = holder.Current?.Pepper
                ?? throw new InvalidOperationException("No está cargado el pepper.");
            return new PepperedPasswordHasher<ApplicationUser>(
                services.GetRequiredService<PasswordHasher<ApplicationUser>>(),
                PepperKeyRing.FromCurrentKey(pepper));
        });

        IdentitySession.Add(builder.Services);
        OpenIddictServerSetup.Add(builder);

        builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();
        configureServices?.Invoke(builder.Services);

        // El orden respecto a AddIdentityCookies da igual: el repositorio en memoria se fija
        // en KeyManagementOptions y el de disco solo entra si XmlRepository sigue vacío (RS-57).
        builder.AddCryptoLabDataProtection(CryptoLabComponent.Identity);

        var app = builder.Build();

        // Antes de crear la base: una configuración incoherente o un .key ausente no debe
        // dejar un esquema a medio hacer (RNF-13, RS-35).
        app.UseCryptoLab(CryptoLabComponent.Identity);

        // El esquema vacío se crea siempre con EnsureCreated, como la POC 0001: sin
        // migraciones ni dotnet-ef, que no están aprobados. El cliente OIDC se registra en
        // todos los entornos y necesita las tablas (oidc-client-registration.md §3). Los
        // datos iniciales (seed) se cargan solo en Development (RF-01, US-21 ❌6). SQLite no crea la
        // carpeta, así que se crea antes.
        var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        var databaseDirectory = Path.GetDirectoryName(Path.GetFullPath(dataSource));
        if (!string.IsNullOrEmpty(databaseDirectory))
        {
            Directory.CreateDirectory(databaseDirectory);
        }

        using (var scope = app.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            database.Database.EnsureCreated();
            // EnsureCreated no crea triggers. Sin ellos, ExecuteUpdate borraría la auditoría
            // aunque el contexto rechace el cambio en memoria (RS-38, US-23 ❌3).
            database.Database.ExecuteSqlRaw(
                """
                CREATE TRIGGER IF NOT EXISTS AuditEvents_NoUpdate
                BEFORE UPDATE ON AuditEvents
                BEGIN
                    SELECT RAISE(ABORT, 'La auditoría solo admite inserciones.');
                END;
                """);
            database.Database.ExecuteSqlRaw(
                """
                CREATE TRIGGER IF NOT EXISTS AuditEvents_NoDelete
                BEFORE DELETE ON AuditEvents
                BEGIN
                    SELECT RAISE(ABORT, 'La auditoría solo admite inserciones.');
                END;
                """);
            // Create es síncrono y el arranque no tiene un SynchronizationContext: el registro
            // del cliente termina antes de escuchar (oidc-client-registration.md §3).
            OpenIddictServerSetup.EnsureClientAsync(scope.ServiceProvider).GetAwaiter().GetResult();
            // Después del cliente: el seed solo corre en Development y solo si la
            // configuración lo pide (RF-01, US-21 ❌6). En cualquier otro caso no inserta.
            DevelopmentSeed.EnsureAsync(scope.ServiceProvider, app.Environment, app.Configuration)
                .GetAwaiter()
                .GetResult();
        }

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
        app.UseHttpsRedirection();
        // OpenIddict valida /connect/* dentro de este middleware y, con passthrough, sigue
        // hasta el endpoint (T05).
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();
        app.MapStaticAssets(StaticAssetsManifest());
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();
        app.MapAdditionalIdentityEndpoints();
        OpenIddictEndpoints.Map(app);
        return app;
    }

    /// <summary>
    /// El manifiesto junto al ensamblado, no el del proceso que hospeda las pruebas:
    /// <c>MapStaticAssets</c> si no, busca el del entry point (<c>testhost</c>).
    /// </summary>
    private static string StaticAssetsManifest()
    {
        var directory = Path.GetDirectoryName(typeof(CryptoLabIdentityHost).Assembly.Location)!;
        return Path.Combine(directory, "CryptoLab.Identity.staticwebassets.endpoints.json");
    }
}
