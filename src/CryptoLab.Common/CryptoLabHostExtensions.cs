// Errores, cabeceras y arranque común de los tres componentes (RS-54, RS-56, RS-57, T03).
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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

    /// <summary>Escribe las dos cabeceras. Una transferencia bajo el umbral se confirma con un clic (RS-54).</summary>
    public static void Apply(HttpResponse response)
    {
        response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
        response.Headers.XFrameOptions = FrameOptions;
    }
}

/// <summary>
/// Id de correlación de la petición. Viaja en la respuesta y en el log del error (RS-56).
/// </summary>
public static partial class CorrelationIds
{
    /// <summary>Cabecera que acepta un id de quien llama y que la respuesta devuelve.</summary>
    public const string HeaderName = "X-Correlation-ID";

    /// <summary>
    /// Usa el id de la petición si es un token corto, o el que generó Kestrel.
    /// </summary>
    /// <remarks>
    /// Se rechazan saltos de línea y otro texto libre: el id se escribe en el log como
    /// parámetro, y un valor con un salto fabricaría una línea falsa (RS-40).
    /// </remarks>
    public static string FromRequest(HttpRequest request)
    {
        if (request.Headers.TryGetValue(HeaderName, out var supplied)
            && SafeToken().IsMatch(supplied.ToString()))
        {
            return supplied.ToString();
        }

        return request.HttpContext.TraceIdentifier;
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{1,128}$")]
    private static partial Regex SafeToken();
}

/// <summary>
/// Registra el error sin devolver la traza. En la API responde <see cref="ProblemDetails"/>;
/// en la web y en identidad deja que se vuelva a ejecutar <c>/Error</c> (RS-56).
/// </summary>
public sealed class CryptoLabExceptionHandler : IExceptionHandler
{
    /// <summary>
    /// Texto de la excepción que lanza la ruta de prueba. No es un secreto de la app:
    /// la prueba comprueba que la respuesta no lo contiene y el log sí (US-21 ❌7).
    /// </summary>
    public const string TestExceptionMarker = "detalle-interno-no-mostrar";

    private readonly ILogger<CryptoLabExceptionHandler> _logger;
    private readonly CryptoLabComponent _component;

    /// <summary>Crea el manejador del componente que está arrancando.</summary>
    public CryptoLabExceptionHandler(ILogger<CryptoLabExceptionHandler> logger, CryptoLabRuntime runtime)
    {
        _logger = logger;
        _component = runtime.Component;
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // El detalle y la traza se quedan en el log, junto al id de correlación (RS-56, RS-38).
        // La respuesta de abajo no incluye el mensaje de la excepción.
        _logger.LogError(exception, "Error no controlado {CorrelationId}", httpContext.TraceIdentifier);

        if (_component != CryptoLabComponent.Api)
        {
            return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        CryptoLabHeaders.Apply(httpContext.Response);
        httpContext.Response.Headers[CorrelationIds.HeaderName] = httpContext.TraceIdentifier;
        httpContext.Response.ContentType = "application/problem+json";

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "Ocurrió un error.",
            Type = "about:blank",
        };
        problem.Extensions["correlationId"] = httpContext.TraceIdentifier;
        await JsonSerializer.SerializeAsync(httpContext.Response.Body, problem, cancellationToken: cancellationToken);
        return true;
    }
}

/// <summary>Servicios y canalización comunes.</summary>
public static class CryptoLabHostExtensions
{
    /// <summary>Opciones, manejador de errores y el hueco donde queda el par de claves.</summary>
    public static void AddCryptoLab(this WebApplicationBuilder builder, CryptoLabComponent component)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddSingleton(new CryptoLabRuntime(component));
        builder.Services.AddSingleton<LabKeyHolder>();
        builder.Services.AddOptions<CryptoLabOptions>()
            .Bind(builder.Configuration.GetSection(CryptoLabOptions.SectionName));
        builder.Services.AddExceptionHandler<CryptoLabExceptionHandler>();
    }

    /// <summary>
    /// Cierra el registro de Data Protection. Va después de Identity y de las cookies.
    /// </summary>
    public static void SealCryptoLab(this WebApplicationBuilder builder, CryptoLabComponent component)
    {
        ArgumentNullException.ThrowIfNull(builder);
        CryptoLabDataProtection.AddEphemeralDataProtection(builder.Services, component);
    }

    /// <summary>
    /// Valida el arranque y instala cabeceras, id de correlación y el manejador de errores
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

        // El manejador va por fuera. Al reejecutar /Error, el middleware de cabeceras
        // corre otra vez: Response.Clear() del manejador borra las que ya se habían puesto.
        if (component == CryptoLabComponent.Api)
        {
            // UseExceptionHandler() sin ruta ni delegado no arranca: exige uno de los dos
            // aunque haya un IExceptionHandler. La delegación escribe ProblemDetails.
            app.UseExceptionHandler(new ExceptionHandlerOptions
            {
                ExceptionHandler = async context =>
                {
                    var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
                    if (error is null)
                    {
                        return;
                    }

                    var handler = context.RequestServices.GetServices<IExceptionHandler>().Single();
                    await handler.TryHandleAsync(context, error, context.RequestAborted);
                },
            });
        }
        else
        {
            app.UseExceptionHandler("/Error");
        }

        app.Use(async (context, next) =>
        {
            context.TraceIdentifier = CorrelationIds.FromRequest(context.Request);
            context.Response.OnStarting(() =>
            {
                CryptoLabHeaders.Apply(context.Response);
                context.Response.Headers[CorrelationIds.HeaderName] = context.TraceIdentifier;
                return Task.CompletedTask;
            });
            await next(context);
        });

        if (app.Environment.IsDevelopment() && !string.IsNullOrWhiteSpace(options.ThrowOnPath))
        {
            var path = options.ThrowOnPath;
            app.Use(async (context, next) =>
            {
                if (context.Request.Path == path)
                {
                    throw new InvalidOperationException(CryptoLabExceptionHandler.TestExceptionMarker);
                }

                await next(context);
            });
        }
    }
}
