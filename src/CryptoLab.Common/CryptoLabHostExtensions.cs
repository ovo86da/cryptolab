// Errores, cabeceras y arranque común de los tres componentes (RS-54, RS-56, RS-57, T03).
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CryptoLab.Common;

/// <summary>Cabeceras que impiden cargar la app en un iframe (RS-54).</summary>
public static class CryptoLabHeaders
{
    /// <summary>Política mínima: nadie puede enmarcar la respuesta. La CSP completa se descartó (RS-55).</summary>
    public const string ContentSecurityPolicy = "frame-ancestors 'none'";

    /// <summary>El mismo control para navegadores que no aplican <c>frame-ancestors</c> (RS-54).</summary>
    public const string FrameOptions = "DENY";

    /// <summary>Cabecera con la que el servidor devuelve el id de correlación que él mismo generó (RS-56).</summary>
    public const string CorrelationHeaderName = "X-Correlation-ID";

    /// <summary>Escribe las dos cabeceras. Una transferencia bajo el umbral se confirma con un clic (RS-54).</summary>
    public static void Apply(HttpResponse response)
    {
        response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
        response.Headers.XFrameOptions = FrameOptions;
    }
}

/// <summary>
/// Anota el error en el log con el id de correlación y deja que el manejador de la
/// plataforma escriba la respuesta (RS-56).
/// </summary>
public sealed class CryptoLabExceptionHandler : IExceptionHandler
{
    private readonly ILogger<CryptoLabExceptionHandler> _logger;

    /// <summary>Crea el manejador que solo registra.</summary>
    public CryptoLabExceptionHandler(ILogger<CryptoLabExceptionHandler> logger) => _logger = logger;

    /// <inheritdoc />
    public ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // El detalle y la traza se quedan en el log, junto al id que generó el servidor
        // (RS-56). Devolver false deja la página /Error o el ProblemDetails del marco.
        _logger.LogError(exception, "Error no controlado {CorrelationId}", httpContext.TraceIdentifier);
        return ValueTask.FromResult(false);
    }
}

/// <summary>Servicios y canalización comunes.</summary>
public static class CryptoLabHostExtensions
{
    /// <summary>Opciones, anillo en memoria, manejador de errores y el hueco de las claves.</summary>
    /// <remarks>
    /// En la API, <c>AddProblemDetails</c> alimenta a <c>UseExceptionHandler()</c> sin ruta.
    /// La web y el servidor de identidad reejecutan <c>/Error</c>.
    /// </remarks>
    public static void AddCryptoLab(this WebApplicationBuilder builder, CryptoLabComponent component)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddSingleton<LabKeyHolder>();
        builder.Services.AddSingleton<WebClientSecretHolder>();
        builder.Services.AddOptions<CryptoLabOptions>()
            .Bind(builder.Configuration.GetSection(CryptoLabOptions.SectionName));
        builder.Services.AddExceptionHandler<CryptoLabExceptionHandler>();
        if (component == CryptoLabComponent.Api)
        {
            builder.Services.AddProblemDetails(options =>
            {
                options.CustomizeProblemDetails = context =>
                {
                    // El id lo pone el servidor. No se copia el mensaje de la excepción (RS-56).
                    context.ProblemDetails.Detail = null;
                    context.ProblemDetails.Extensions["correlationId"] = context.HttpContext.TraceIdentifier;
                };
            });
        }
    }

    /// <summary>
    /// Data Protection en memoria, con el nombre del componente. El orden respecto a
    /// Identity y a las cookies es indiferente: el repositorio se fija en las opciones y
    /// el de disco solo se usa si <c>XmlRepository</c> sigue vacío.
    /// </summary>
    public static void AddCryptoLabDataProtection(this WebApplicationBuilder builder, CryptoLabComponent component)
    {
        ArgumentNullException.ThrowIfNull(builder);
        CryptoLabDataProtection.AddInMemoryDataProtection(builder.Services, component);
    }

    /// <summary>
    /// Valida el arranque y instala cabeceras, el id de correlación y el manejador de errores
    /// en cualquier entorno, también en Development (RS-56).
    /// </summary>
    public static void UseCryptoLab(this WebApplication app, CryptoLabComponent component)
    {
        ArgumentNullException.ThrowIfNull(app);
        var options = app.Services.GetRequiredService<IOptions<CryptoLabOptions>>().Value;
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("CryptoLab.Startup");
        var keys = CryptoLabStartup.Ensure(options, component, logger);
        if (keys is not null)
        {
            app.Services.GetRequiredService<LabKeyHolder>().Set(keys);
        }

        if (component == CryptoLabComponent.Web)
        {
            var secret = CryptoLabStartup.ReadWebClientSecret(options, logger);
            app.Services.GetRequiredService<WebClientSecretHolder>().Set(secret);
        }

        // Por fuera del resto. Al reejecutar /Error el middleware de cabeceras corre otra vez:
        // Response.Clear() del manejador borra las que ya se habían puesto.
        if (component == CryptoLabComponent.Api)
        {
            app.UseExceptionHandler();
        }
        else
        {
            app.UseExceptionHandler("/Error", createScopeForErrors: true);
        }

        app.Use(async (context, next) =>
        {
            // El id es el de Kestrel. No se toma de X-Correlation-ID: quien llama podría
            // elegir el valor que luego aparece en el log (RS-56, RS-40).
            context.Response.OnStarting(() =>
            {
                CryptoLabHeaders.Apply(context.Response);
                context.Response.Headers[CryptoLabHeaders.CorrelationHeaderName] = context.TraceIdentifier;
                return Task.CompletedTask;
            });
            await next(context);
        });
    }
}
