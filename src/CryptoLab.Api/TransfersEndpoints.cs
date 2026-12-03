// Consulta del titular y alta de transferencias (RF-26, RF-27, RS-33, T14).
// Los rechazos que RS-25 responde antes del servicio también quedan en la auditoría (T16).
using System.Globalization;
using System.Text.Json;
using System.Threading.RateLimiting;
using CryptoLab.Api.Data;
using CryptoLab.Common;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CryptoLab.Api;

/// <summary>Titular enmascarado de una cuenta de destino (RF-27).</summary>
/// <param name="AccountNumber">Los diez dígitos consultados.</param>
/// <param name="MaskedHolder">Por ejemplo, <c>Br*** T.</c></param>
public sealed record RecipientResponse(string AccountNumber, string MaskedHolder);

/// <summary><c>GET /v1/recipients/{accountNumber}</c> y <c>POST /v1/transfers</c>.</summary>
public static class TransfersEndpoints
{
    /// <summary>Registra el servicio, la marca en curso y el limitador de 10 por minuto (RS-33).</summary>
    public static void Add(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<TransferAudit>();
        builder.Services.AddScoped<TransferService>();
        builder.Services.AddSingleton<TransferInFlight>();
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = OnRateLimited;
            options.AddPolicy(TransferRules.RecipientLookupPolicy, httpContext =>
            {
                var subject = ApiSubject.Read(httpContext.User);
                if (subject is null)
                {
                    // Sin sujeto no hay cuota que compartir: la autorización ya respondió 401.
                    return RateLimitPartition.GetNoLimiter("anonymous");
                }

                // Ventana fija por sub, exista o no la cuenta. Así no se pueden recorrer números (RS-33).
                // El 10 sale de la configuración ya validada al arrancar (RNF-13, pregunta 15).
                var lookups = httpContext.RequestServices
                    .GetRequiredService<IOptions<CryptoLabOptions>>()
                    .Value
                    .RecipientLookupsPerMinute;
                return RateLimitPartition.GetFixedWindowLimiter(subject, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = lookups,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                });
            });
        });
    }

    /// <summary>Registra las dos rutas. Las de cuentas siguen en <see cref="AccountsEndpoints"/>.</summary>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/v1/recipients/{accountNumber}", Lookup)
            .RequireAuthorization(ApiAuthentication.PolicyName)
            .RequireRateLimiting(TransferRules.RecipientLookupPolicy);
        app.MapPost("/v1/transfers", Create)
            .RequireAuthorization(ApiAuthentication.PolicyName);
    }

    private static async Task<IResult> Lookup(
        string accountNumber,
        HttpContext httpContext,
        ApiDbContext database,
        CancellationToken cancellationToken)
    {
        if (ApiSubject.Read(httpContext.User) is null)
        {
            return ApiProblems.Unauthorized(httpContext);
        }

        // Un número mal formado y uno que no existe devuelven el mismo problema.
        // Distinguirlos le diría al cliente cómo están armados los números (RS-33).
        if (!TransferPayload.IsAccountNumber(accountNumber))
        {
            return ApiProblems.DestinationUnavailable(httpContext);
        }

        var holder = await database.Accounts.AsNoTracking()
            .Where(account => account.Number == accountNumber)
            .Select(account => account.HolderName)
            .SingleOrDefaultAsync(cancellationToken);
        if (holder is null)
        {
            return ApiProblems.DestinationUnavailable(httpContext);
        }

        return Results.Ok(new RecipientResponse(accountNumber, HolderNames.Mask(holder)));
    }

    private static async Task<IResult> Create(
        HttpContext httpContext,
        ApiDbContext database,
        TransferService transfers,
        TransferAudit audit,
        CancellationToken cancellationToken)
    {
        var subject = ApiSubject.Read(httpContext.User);
        if (subject is null)
        {
            return ApiProblems.Unauthorized(httpContext);
        }

        // El 401 de un token ausente no es una transferencia: lo responde JwtBearer o el
        // hueco de arriba, y no hay sujeto que anotar. A partir de aquí el sujeto existe.
        async Task<IResult> RejectAsync(string reason, IResult problem)
        {
            await audit.RecordAsync(
                new TransferAuditEntry(TransferAudit.Rejected, TransferAudit.Failure, subject, Reason: reason),
                cancellationToken);
            return problem;
        }

        if (!httpContext.Request.Headers.TryGetValue("Idempotency-Key", out var keyHeader)
            || !Guid.TryParseExact(keyHeader.ToString(), "D", out var key))
        {
            return await RejectAsync(TransferAudit.ReasonValidation, ApiProblems.Validation(httpContext));
        }

        TransferPayload payload;
        try
        {
            using var document = await JsonDocument.ParseAsync(httpContext.Request.Body, cancellationToken: cancellationToken);
            payload = TransferPayload.Read(document.RootElement);
        }
        catch (JsonException)
        {
            return await RejectAsync(TransferAudit.ReasonValidation, ApiProblems.Validation(httpContext));
        }

        if (payload.Malformed || !payload.HasSourceAccount)
        {
            return await RejectAsync(TransferAudit.ReasonValidation, ApiProblems.Validation(httpContext));
        }

        // RS-25: el dueño va antes que el formato del monto. Un origen ajeno con 50.5 sigue en 404,
        // el mismo cuerpo que una cuenta que no existe, y no se mira el destino. Ese intento
        // también se audita: es una transferencia rechazada sobre una cuenta ajena (RS-38).
        var ownsSource = await database.Accounts.AnyAsync(
            account => account.Id == payload.SourceAccountId && account.OwnerSubject == subject,
            cancellationToken);
        if (!ownsSource)
        {
            return await RejectAsync(TransferAudit.ReasonNotFound, ApiProblems.NotFound(httpContext));
        }

        if (payload.AmountRejectedByDeserializer || payload.AmountBelowMinimum
            || payload.DestinationRejected || payload.HasExtraProperties)
        {
            return await RejectAsync(TransferAudit.ReasonValidation, ApiProblems.Validation(httpContext));
        }

        // auth_time y step_up_id salen del token. Un campo del cuerpo no demostraría la reautenticación (RS-14, T18b).
        var outcome = await transfers.ExecuteAsync(
            subject,
            key,
            payload.ToInput(),
            payload.DescriptionRejected,
            ApiSubject.ReadAuthTime(httpContext.User),
            ApiSubject.ReadStepUpId(httpContext.User),
            httpContext.TraceIdentifier,
            cancellationToken);
        return outcome.ToResult(httpContext);
    }

    private static async ValueTask OnRateLimited(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var httpContext = context.HttpContext;
        if (httpContext.Response.HasStarted)
        {
            return;
        }

        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            var seconds = (int)Math.Ceiling(retryAfter.TotalSeconds);
            if (seconds < 0)
            {
                seconds = 0;
            }

            // La pregunta 15 pide Retry-After junto al 429. El limitador calcula cuánto falta de la ventana.
            httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        }

        await ApiProblems.TooManyRequests(httpContext).ExecuteAsync(httpContext);
    }
}
