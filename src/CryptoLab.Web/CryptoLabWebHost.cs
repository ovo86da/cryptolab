// Web de CryptoLab: Blazor Web App que hace de BFF (ADR 0001). La sesión OIDC, la
// renovación y el cierre están en T17. La configuración, las cabeceras y el error
// genérico son los comunes (T03).
using CryptoLab.Common;
using CryptoLab.Web.Components;

namespace CryptoLab.Web;

/// <summary>Construye la web.</summary>
public static class CryptoLabWebHost
{
    /// <summary>
    /// Arma la aplicación. <paramref name="configure"/> lo usan las pruebas para cambiar
    /// la configuración antes de validar el arranque.
    /// </summary>
    public static WebApplication Create(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);
        if (!builder.Services.Any(descriptor => descriptor.ServiceType == typeof(TimeProvider)))
        {
            builder.Services.AddSingleton(TimeProvider.System);
        }

        builder.AddCryptoLab(CryptoLabComponent.Web);
        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();
        // El modo interactivo queda registrado, pero ninguna acción que cambia estado lo usa:
        // el cierre y el POST de transferencia son formularios con antiforgery (RS-53).
        // HttpConnectionDispatcher de ASP.NET Core 10.0 no compara el Origin del circuito.
        // Si una tarea posterior mueve una acción sensible al circuito, hay que rechazar
        // /_blazor cuando Origin no es scheme://host de esta web, puerto incluido.
        WebAuthentication.Add(builder);
        builder.AddCryptoLabDataProtection(CryptoLabComponent.Web);

        var app = builder.Build();
        app.UseCryptoLab(CryptoLabComponent.Web);

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
        app.UseHttpsRedirection();
        app.UseAuthentication();
        app.UseAuthorization();
        // Después de la autenticación: el token manda sobre el veredicto de Origin (RS-53).
        app.UseAntiforgery();
        // El middleware anota el fallo y deja seguir. Un 4xx después lo reejecuta
        // UseStatusCodePages y esa segunda lectura del formulario lanza. El 400 se
        // cierra aquí, antes de la acción (RS-53).
        WebEndpoints.RejectInvalidAntiforgery(app);
        app.MapStaticAssets(StaticAssetsManifest());
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();
        WebEndpoints.Map(app);
        return app;
    }

    /// <summary>
    /// El manifiesto junto al ensamblado, no el del proceso que hospeda las pruebas:
    /// <c>MapStaticAssets</c> si no, busca el del entry point (<c>testhost</c>).
    /// </summary>
    private static string StaticAssetsManifest()
    {
        var directory = Path.GetDirectoryName(typeof(CryptoLabWebHost).Assembly.Location)!;
        return Path.Combine(directory, "CryptoLab.Web.staticwebassets.endpoints.json");
    }
}
