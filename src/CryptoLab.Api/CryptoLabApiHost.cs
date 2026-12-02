// API de CryptoLab: validación del access token, cuentas y movimientos (T13, ADR 0001).
// La configuración, las cabeceras y el error genérico son los comunes (T03).
using CryptoLab.Common;

namespace CryptoLab.Api;

/// <summary>Construye la API.</summary>
public static class CryptoLabApiHost
{
    /// <summary>
    /// Arma la aplicación. <paramref name="configure"/> lo usan las pruebas para cambiar
    /// la configuración antes de validar el arranque. <paramref name="configureServices"/>
    /// corre después de JwtBearer, para que una prueba pueda fijar la clave de firma
    /// sin llamar al servidor de identidad.
    /// </summary>
    public static WebApplication Create(
        string[] args,
        Action<WebApplicationBuilder>? configure = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);
        builder.AddCryptoLab(CryptoLabComponent.Api);
        ApiAuthentication.Add(builder);
        ApiDatabase.Add(builder);
        configureServices?.Invoke(builder.Services);
        builder.AddCryptoLabDataProtection(CryptoLabComponent.Api);

        var app = builder.Build();
        // Antes de crear la base: una configuración incoherente no deja un esquema a medias (RNF-13).
        app.UseCryptoLab(CryptoLabComponent.Api);
        ApiDatabase.EnsureCreated(app);

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.UseHttpsRedirection();
        app.UseAuthentication();
        app.UseAuthorization();
        AccountsEndpoints.Map(app);
        return app;
    }
}
