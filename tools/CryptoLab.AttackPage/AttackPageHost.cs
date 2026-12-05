// Arranque de la página de ataque (T19, S02): servicios, validación de la configuración y
// rutas. Program.cs lo llama, y las pruebas también, para comprobar que no arranca con un
// IdentityOrigin distinto del servidor de identidad del laboratorio.

namespace CryptoLab.AttackPage;

/// <summary>Construye la aplicación de la página de ataque.</summary>
public static class AttackPageHost
{
    /// <summary>Crea la aplicación lista para <c>Run</c>, con la configuración validada al arrancar.</summary>
    /// <param name="args">Argumentos de la línea de comandos.</param>
    /// <param name="configure">Ajustes del builder antes de construir; las pruebas cambian aquí la configuración.</param>
    public static WebApplication Create(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<PasskeyRelay>();
        builder.Services.AddOptions<AttackPageOptions>()
            .Bind(builder.Configuration.GetSection(AttackPageOptions.SectionName))
            // El arranque falla con cualquier otro origen: la herramienta no se puede apuntar
            // a otro sitio cambiando la configuración (H-10, S02).
            .Validate(
                static options => AttackPageOptions.IsAllowedIdentityOrigin(options.IdentityOrigin),
                $"AttackPage:IdentityOrigin debe ser {AttackPageOptions.AllowedIdentityOrigin}, el servidor de identidad del laboratorio.")
            .ValidateOnStart();
        configure?.Invoke(builder);

        var app = builder.Build();

        // Sin frame-ancestors ni antiforgery a propósito: es el sitio del atacante, no un
        // componente del banco. Ninguna lista de permitidos del banco lo incluye
        // (oidc-client-registration.md §1). vulnerable/confirm.html depende de esto: es la
        // pantalla simulada que se deja enmarcar en la demostración de clickjacking (RS-54).
        app.UseDefaultFiles();
        app.UseStaticFiles();
        PasskeyRelayEndpoints.Map(app);
        return app;
    }
}
