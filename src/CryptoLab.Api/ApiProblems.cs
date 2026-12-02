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

    /// <summary>Origen y destino son la misma cuenta (RS-25).</summary>
    public const string SameAccountType = "https://cryptolab.test/problems/same-account";

    /// <summary>El destino no existe. El mismo texto para cualquier número (RS-33).</summary>
    public const string DestinationUnavailableType = "https://cryptolab.test/problems/destination-unavailable";

    /// <summary>Más de USD 5.000 a un tercero (RS-27).</summary>
    public const string PerTransferLimitType = "https://cryptolab.test/problems/per-transfer-limit";

    /// <summary>Más de USD 10.000 a terceros en 24 horas (RS-27).</summary>
    public const string DailyLimitType = "https://cryptolab.test/problems/daily-limit";

    /// <summary>El débito condicional no encontró saldo (RS-26, RS-27).</summary>
    public const string InsufficientFundsType = "https://cryptolab.test/problems/insufficient-funds";

    /// <summary>La misma clave con otro origen, destino o monto (RS-29).</summary>
    public const string IdempotencyMismatchType = "https://cryptolab.test/problems/idempotency-key-mismatch";

    /// <summary>La misma clave todavía no terminó (RS-29).</summary>
    public const string IdempotencyInProgressType = "https://cryptolab.test/problems/idempotency-in-progress";

    /// <summary>El acumulado de 24 horas supera el umbral y no hay reautenticación (RF-29).</summary>
    public const string StepUpRequiredType = "https://cryptolab.test/problems/step-up-required";

    /// <summary>Se superó el límite de consultas del titular (RS-33).</summary>
    public const string TooManyRequestsType = "https://cryptolab.test/problems/too-many-requests";

    /// <summary>401. El título no dice si falló la firma, el emisor o el scope.</summary>
    public static IResult Unauthorized(HttpContext httpContext) =>
        Create(httpContext, StatusCodes.Status401Unauthorized, UnauthorizedType, "Hace falta un access token válido.");

    /// <summary>404 de una cuenta, propia o no.</summary>
    public static IResult NotFound(HttpContext httpContext) =>
        Create(httpContext, StatusCodes.Status404NotFound, NotFoundType, "No se encontró la cuenta.");

    /// <summary>400 de paginación o de un monto que no es un entero en centavos. No repite el valor (RS-56).</summary>
    public static IResult Validation(HttpContext httpContext) =>
        Create(httpContext, StatusCodes.Status400BadRequest, ValidationType, "La solicitud no es válida.");

    /// <summary>404 de la consulta del titular. Igual para cualquier número que no está (RS-33).</summary>
    public static IResult DestinationUnavailable(HttpContext httpContext) =>
        Create(httpContext, StatusCodes.Status404NotFound, DestinationUnavailableType, "El destino no está disponible.");

    /// <summary>429. El limitador de ASP.NET Core ya puso <c>Retry-After</c> (RS-33).</summary>
    public static IResult TooManyRequests(HttpContext httpContext) =>
        Create(httpContext, StatusCodes.Status429TooManyRequests, TooManyRequestsType, "Demasiadas consultas del titular.");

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
