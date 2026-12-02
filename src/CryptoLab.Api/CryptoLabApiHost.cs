// API de CryptoLab: access token, cuentas, movimientos y transferencias (T13, T14, ADR 0001).
// El seed de las cuentas de laboratorio, solo en Development, está en T12.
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
        // Si la prueba ya registró un TimeProvider, no se añade el del sistema: un segundo
        // registro ganaría al resolver y las 24 horas dejarían de ser las del reloj de la prueba.
        if (!builder.Services.Any(descriptor => descriptor.ServiceType == typeof(TimeProvider)))
        {
            builder.Services.AddSingleton(TimeProvider.System);
        }

        ApiAuthentication.Add(builder);
        ApiDatabase.Add(builder);
        TransfersEndpoints.Add(builder);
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
        // Después de la autorización: la cuota es por sub, y un 401 no la consume (RS-33).
        app.UseRateLimiter();
        AccountsEndpoints.Map(app);
        TransfersEndpoints.Map(app);
        return app;
    }
}
