// Errores de la API como problem+json (RFC 9457, openapi.yaml, T13). Sin el motivo interno.
namespace CryptoLab.Api;

/// <summary>Problemas que devuelve la API. El mismo cuerpo no confirma si una cuenta ajena existe (RS-30).</summary>
public static class ApiProblems
{
    /// <summary>Token ausente o inválido (US-18 ❌10).</summary>
    public const string UnauthorizedType = "https://cryptolab.test/problems/unauthorized";

    /// <summary>La cuenta no está o no es del usuario. No se distingue (RS-30).</summary>
    public const string NotFoundType = "https://cryptolab.test/problems/not-found";

    /// <summary>Paginación u otro dato que no cumple el contrato.</summary>
    public const string ValidationType = "https://cryptolab.test/problems/validation";

    /// <summary>401. El título no dice si falló la firma, el emisor o el scope.</summary>
    public static IResult Unauthorized(HttpContext httpContext) =>
        Create(httpContext, StatusCodes.Status401Unauthorized, UnauthorizedType, "Hace falta un access token válido.");

    /// <summary>404 de una cuenta, propia o no.</summary>
    public static IResult NotFound(HttpContext httpContext) =>
        Create(httpContext, StatusCodes.Status404NotFound, NotFoundType, "No se encontró la cuenta.");

    /// <summary>400 de paginación. No repite el valor recibido (RS-56).</summary>
    public static IResult Validation(HttpContext httpContext) =>
        Create(httpContext, StatusCodes.Status400BadRequest, ValidationType, "La solicitud no es válida.");

    /// <summary>Escribe el problema en la respuesta. Lo usa el desafío de JwtBearer, que no devuelve un <see cref="IResult"/>.</summary>
    public static Task WriteAsync(HttpContext httpContext, IResult problem) =>
        problem.ExecuteAsync(httpContext);

    private static IResult Create(HttpContext httpContext, int status, string type, string title) =>
        Results.Problem(
            type: type,
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?>
            {
                // El mismo id que el log. Lo pone el servidor, no quien llama (RS-56).
                ["correlationId"] = httpContext.TraceIdentifier,
            });
}
