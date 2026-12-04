// Página de ataque de la demostración (T19): CSRF, clickjacking y passkey pedida desde
// otro origin. Sirve las páginas de wwwroot en https://localhost:7199 (mismo sitio que el
// banco, otro origen) y en http://127.0.0.1:7198 (otro sitio), y hace de servidor del
// phishing en la página de passkey (PasskeyRelay).
using CryptoLab.AttackPage;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<PasskeyRelay>();
builder.Services.AddOptions<AttackPageOptions>()
    .Bind(builder.Configuration.GetSection(AttackPageOptions.SectionName))
    .Validate(
        static options => Uri.TryCreate(options.IdentityOrigin, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps,
        "AttackPage:IdentityOrigin debe ser la URL https del servidor de identidad.")
    .ValidateOnStart();

var app = builder.Build();

// Sin frame-ancestors ni antiforgery a propósito: es el sitio del atacante, no un
// componente del banco. Ninguna lista de permitidos del banco lo incluye
// (oidc-client-registration.md §1). vulnerable/confirm.html depende de esto: es la
// pantalla simulada que se deja enmarcar en la demostración de clickjacking (RS-54).
app.UseDefaultFiles();
app.UseStaticFiles();
PasskeyRelayEndpoints.Map(app);

app.Run();
