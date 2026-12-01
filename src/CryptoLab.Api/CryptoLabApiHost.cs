// API de CryptoLab: cuentas y transferencias (ADR 0001). La validación del token y los
// endpoints de openapi.yaml llegan en T13. La configuración, las cabeceras y el error
// genérico son los comunes (T03).
using CryptoLab.Common;

namespace CryptoLab.Api;

/// <summary>Construye la API.</summary>
public static class CryptoLabApiHost
{
    /// <summary>
    /// Arma la aplicación. <paramref name="configure"/> lo usan las pruebas para cambiar
    /// la configuración antes de validar el arranque.
    /// </summary>
    public static WebApplication Create(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);
        builder.AddCryptoLab(CryptoLabComponent.Api);
        builder.AddCryptoLabDataProtection(CryptoLabComponent.Api);

        var app = builder.Build();
        app.UseCryptoLab(CryptoLabComponent.Api);
        return app;
    }
}
