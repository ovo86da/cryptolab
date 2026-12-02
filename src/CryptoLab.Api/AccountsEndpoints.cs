// Consulta de cuentas y movimientos (RF-25, RF-30, T13). No hay alta de dinero ni edición del historial.
using CryptoLab.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Api;

/// <summary>Cuerpo de <c>GET /v1/accounts</c>.</summary>
/// <param name="Id">Identificador de la cuenta.</param>
/// <param name="Number">Diez dígitos.</param>
/// <param name="Kind"><c>checking</c> o <c>savings</c>.</param>
/// <param name="BalanceCents">Saldo en centavos.</param>
/// <param name="Currency">Siempre <c>USD</c>.</param>
public sealed record AccountResponse(Guid Id, string Number, string Kind, long BalanceCents, string Currency);

/// <summary>Contraparte enmascarada de un movimiento (RF-30).</summary>
/// <param name="MaskedHolder">Titular enmascarado.</param>
/// <param name="AccountLast4">Últimos cuatro dígitos.</param>
public sealed record CounterpartyResponse(string MaskedHolder, string AccountLast4);

/// <summary>Un movimiento del historial.</summary>
/// <param name="Id">Identificador.</param>
/// <param name="OccurredAt">Instante en UTC.</param>
/// <param name="Kind"><c>debit</c> o <c>credit</c>.</param>
/// <param name="AmountCents">Monto en centavos.</param>
/// <param name="Counterparty">Contraparte enmascarada.</param>
/// <param name="BalanceAfterCents">Saldo resultante, en centavos.</param>
/// <param name="Description">Texto del usuario, si lo hay.</param>
public sealed record MovementResponse(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Kind,
    long AmountCents,
    CounterpartyResponse Counterparty,
    long BalanceAfterCents,
    string? Description);

/// <summary>Una página de movimientos, del más reciente al más antiguo.</summary>
/// <param name="Items">Movimientos de esta página.</param>
/// <param name="Page">Página, desde 1.</param>
/// <param name="PageSize">Tamaño pedido.</param>
/// <param name="HasMore"><c>true</c> si hay otra página.</param>
public sealed record MovementPageResponse(
    IReadOnlyList<MovementResponse> Items,
    int Page,
    int PageSize,
    bool HasMore);

/// <summary><c>GET /v1/accounts</c> y <c>GET /v1/accounts/{accountId}/movements</c>.</summary>
public static class AccountsEndpoints
{
    /// <summary>Página por defecto. Parámetro <c>page</c> del contrato.</summary>
    public const int DefaultPage = 1;

    /// <summary>Tamaño por defecto. Parámetro <c>pageSize</c> del contrato.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>Tamaño máximo. El contrato no pasa de 50.</summary>
    public const int MaxPageSize = 50;

    /// <summary>Registra las dos lecturas. No hay rutas para crear, editar o borrar movimientos (RS-30).</summary>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var accounts = app.MapGroup("/v1/accounts").RequireAuthorization(ApiAuthentication.PolicyName);
        accounts.MapGet("/", ListAccounts);
        accounts.MapGet("/{accountId:guid}/movements", ListMovements);
    }

    private static async Task<IResult> ListAccounts(HttpContext httpContext, ApiDbContext database, CancellationToken cancellationToken)
    {
        var subject = Subject(httpContext.User);
        if (subject is null)
        {
            return ApiProblems.Unauthorized(httpContext);
        }

        var accounts = await database.Accounts
            .Where(account => account.OwnerSubject == subject)
            .OrderBy(account => account.Kind)
            .ThenBy(account => account.Number)
            .Select(account => new AccountResponse(
                account.Id,
                account.Number,
                account.Kind,
                account.BalanceCents,
                Account.CurrencyCode))
            .ToListAsync(cancellationToken);

        return Results.Ok(accounts);
    }

    private static async Task<IResult> ListMovements(
        Guid accountId,
        int? page,
        int? pageSize,
        HttpContext httpContext,
        ApiDbContext database,
        CancellationToken cancellationToken)
    {
        var subject = Subject(httpContext.User);
        if (subject is null)
        {
            return ApiProblems.Unauthorized(httpContext);
        }

        var pageNumber = page ?? DefaultPage;
        var size = pageSize ?? DefaultPageSize;
        if (pageNumber < 1 || size < 1 || size > MaxPageSize)
        {
            return ApiProblems.Validation(httpContext);
        }

        // El id solo no basta: sería el historial de otro (US-16 ❌3, RS-30).
        // Si no es del sujeto, la respuesta es la misma que si el id no existiera.
        var owned = await database.Accounts
            .AnyAsync(account => account.Id == accountId && account.OwnerSubject == subject, cancellationToken);
        if (!owned)
        {
            return ApiProblems.NotFound(httpContext);
        }

        var skip = (pageNumber - 1L) * size;
        if (skip > int.MaxValue)
        {
            return ApiProblems.Validation(httpContext);
        }

        // Uno de más para saber si hay otra página sin un COUNT.
        var rows = await database.Movements
            .Where(movement => movement.AccountId == accountId)
            .OrderByDescending(movement => movement.OccurredAt)
            .ThenByDescending(movement => movement.Id)
            .Skip((int)skip)
            .Take(size + 1)
            .ToListAsync(cancellationToken);

        var hasMore = rows.Count > size;
        var items = rows.Take(size).Select(movement => new MovementResponse(
            movement.Id,
            movement.OccurredAt,
            movement.Kind,
            movement.AmountCents,
            new CounterpartyResponse(movement.CounterpartyMaskedHolder, movement.CounterpartyAccountLast4),
            movement.BalanceAfterCents,
            movement.Description)).ToList();

        return Results.Ok(new MovementPageResponse(items, pageNumber, size, hasMore));
    }

    /// <summary>
    /// Lee <c>sub</c> tal como lo emite OpenIddict. No se usa <c>NameIdentifier</c>:
    /// con <c>MapInboundClaims</c> en false son claims distintos, y aceptar el largo
    /// permitiría un token que no trae el sujeto que la API espera (RS-25).
    /// </summary>
    private static string? Subject(System.Security.Claims.ClaimsPrincipal principal)
    {
        var subject = principal.FindFirst("sub")?.Value;
        return string.IsNullOrEmpty(subject) ? null : subject;
    }
}
