// Servidor de identidad de CryptoLab (ADR 0001). En T01 es la plantilla
// "blazor -au Individual" de .NET 10, como en la POC 0001, sin los paquetes que no
// están aprobados (página de errores de EF y migraciones). La sesión, OpenIddict,
// las contraseñas, el TOTP y las passkeys llegan de T04 a T08. En Development crea su
// base en data/ al arrancar (T02), para que "reset" vuelva al estado inicial (RF-02).
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using CryptoLab.Identity.Components;
using CryptoLab.Identity.Components.Account;
using CryptoLab.Identity.Data;

var builder = WebApplication.CreateBuilder(args);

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

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlite(connectionString));

builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = true;
        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    // Esquema con EnsureCreated, como la POC 0001: sin migraciones ni dotnet-ef, que no
    // están aprobados. Después de "reset" (RF-02) la base no existe y se crea aquí; el
    // seed de usuarios llega en T12. SQLite no crea la carpeta, así que se crea antes.
    var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dataSource))!);
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreated();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapAdditionalIdentityEndpoints();

app.Run();
