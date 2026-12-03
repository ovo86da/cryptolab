// POST /v1/transfers: validación, saldo, límites, idempotencia y step-up (T14, T15, T18b).
// Cada aceptación y cada rechazo definitivo quedan en la auditoría de solo inserción (T16).
using System.Text.Json;
using CryptoLab.Api.Data;
using CryptoLab.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace CryptoLab.Api;

/// <summary>Cuerpo de una transferencia hecha, el <c>TransferResult</c> del contrato.</summary>
/// <param name="TransferId">Identificador de la transferencia.</param>
/// <param name="SourceAccountId">Cuenta de origen.</param>
/// <param name="DestinationAccountNumber">Diez dígitos del destino.</param>
/// <param name="AmountCents">Monto en centavos.</param>
/// <param name="SourceBalanceAfterCents">Saldo del origen después del débito.</param>
/// <param name="CreatedAt">Instante en UTC.</param>
/// <param name="Kind"><c>own-accounts</c> o <c>third-party</c>.</param>
/// <param name="StepUpUsed"><c>true</c> si la transferencia consumió una reautenticación (RF-29).</param>
public sealed record TransferResponse(
    Guid TransferId,
    Guid SourceAccountId,
    string DestinationAccountNumber,
    long AmountCents,
    long SourceBalanceAfterCents,
    DateTimeOffset CreatedAt,
    string Kind,
    bool StepUpUsed);

/// <summary>Lo que el endpoint escribe. El cuerpo guardado se repite tal cual (RS-29).</summary>
public sealed record TransferOutcome(
    int StatusCode,
    string ContentType,
    string Body,
    bool Replayed,
    bool StepUp,
    Guid? StepUpId = null)
{
    /// <summary><c>application/json</c>.</summary>
    public const string Json = "application/json";

    /// <summary><c>application/problem+json</c>.</summary>
    public const string Problem = "application/problem+json";

    /// <summary>Escribe el cuerpo y, si toca, la reautenticación o la marca de reintento.</summary>
    public IResult ToResult(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        if (StepUp)
        {
            // RFC 9470, y el id de este desafío (T18b). No es el 401 de un token inválido:
            // ese lo pone JwtBearer con invalid_token.
            httpContext.Response.Headers.WWWAuthenticate = StepUpId is Guid id
                ? TransferRules.StepUpChallenge(id)
                : TransferRules.StepUpWwwAuthenticate;
        }

        if (Replayed)
        {
            httpContext.Response.Headers["Idempotent-Replayed"] = "true";
        }

        return Results.Content(Body, ContentType, statusCode: StatusCode);
    }
}

/// <summary>
/// Ejecuta la transferencia dentro de la sección serializada por titular.
/// </summary>
public sealed class TransferService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiDbContext _database;
    private readonly TransferInFlight _inFlight;
    private readonly TransferAudit _audit;
    private readonly TimeProvider _clock;
    private readonly CryptoLabOptions _options;
    private readonly ILogger<TransferService> _logger;

    /// <summary>
    /// Rechazo que no comparte la transacción del dinero: se anota cuando esa transacción
    /// ya se revirtió, para no dejar una fila de un hecho que la base deshizo.
    /// </summary>
    private TransferAuditEntry? _pendingAudit;

    /// <summary>Crea el servicio con el reloj inyectado, para que las pruebas no esperen 24 horas.</summary>
    public TransferService(
        ApiDbContext database,
        TransferInFlight inFlight,
        TransferAudit audit,
        TimeProvider clock,
        IOptions<CryptoLabOptions> options,
        ILogger<TransferService> logger)
    {
        _database = database;
        _inFlight = inFlight;
        _audit = audit;
        _clock = clock;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Aplica RS-25 a partir del destino: la autenticación, el dueño y el formato del monto
    /// ya se comprobaron. La clave se inserta en la misma transacción que el dinero.
    /// Si hace falta step-up, <paramref name="authTimeUnixSeconds"/> tiene que ser posterior
    /// al desafío y de menos de 2 minutos, y <paramref name="stepUpId"/> tiene que ser el
    /// de ese desafío; se consume en esa misma transacción (RS-14, T18b).
    /// </summary>
    public async Task<TransferOutcome> ExecuteAsync(
        string subject,
        Guid key,
        TransferInput input,
        bool descriptionRejected,
        long? authTimeUnixSeconds,
        Guid? stepUpId,
        string correlationId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        // 409 antes de tomar el bloqueo: si esperáramos la fila, la primera ya habría terminado
        // y esta recibiría el resultado en vez del conflicto (US-20 ❌3).
        if (!_inFlight.TryEnter(subject, key))
        {
            return Rejected(StatusCodes.Status409Conflict, ApiProblems.IdempotencyInProgressType, "Esa transferencia todavía se está procesando.", correlationId, "idempotency-in-progress");
        }

        try
        {
            await _inFlight.WaitAsync(cancellationToken);
            var outcome = await ExecuteInsideLockAsync(
                subject,
                key,
                input,
                descriptionRejected,
                authTimeUnixSeconds,
                stepUpId,
                correlationId,
                cancellationToken);
            if (_pendingAudit is { } pending)
            {
                _pendingAudit = null;
                // La transacción ya se revirtió al salir del using. Limpiar evita guardar
                // entidades que la base deshizo junto con la fila de auditoría.
                _database.ChangeTracker.Clear();
                await _audit.RecordAsync(pending, cancellationToken);
            }

            return outcome;
        }
        finally
        {
            _inFlight.Exit(subject, key);
        }
    }

    private async Task<TransferOutcome> ExecuteInsideLockAsync(
        string subject,
        Guid key,
        TransferInput input,
        bool descriptionRejected,
        long? authTimeUnixSeconds,
        Guid? stepUpId,
        string correlationId,
        CancellationToken cancellationToken)
    {
        _pendingAudit = null;
        await EnsureLockRowAsync(subject, cancellationToken);
        _database.ChangeTracker.Clear();

        // Microsoft.Data.Sqlite abre con BEGIN IMMEDIATE (el valor por defecto de
        // BeginTransaction) y desde aquí la base entera queda en exclusiva. Por eso, en
        // SQLite, quitar la fila de bloqueo o la condición del débito no cambia el resultado
        // de una carrera. La fila la exige RS-28 y es la que serializa por titular en un
        // motor con bloqueo por fila. La condición "BalanceCents >= monto" en la misma
        // sentencia del débito es la de la pregunta 9. Ninguna de las dos sobra.
        await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);

        // Primera sentencia de la transacción: sin esto, dos peticiones sumarían el mismo
        // acumulado y las dos pasarían (RS-28, pregunta 22).
        var locked = await _database.OwnerLocks
            .Where(row => row.Subject == subject)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Token, row => row.Token + 1), cancellationToken);
        if (locked != 1)
        {
            throw new InvalidOperationException("No está la fila de bloqueo del titular.");
        }

        var now = _clock.GetUtcNow();
        var hash = input.Hash();
        var existing = await _database.IdempotencyRecords
            .SingleOrDefaultAsync(record => record.OwnerSubject == subject && record.Key == key, cancellationToken);
        if (existing is not null && existing.CreatedAt > now - TransferRules.RollingWindow)
        {
            if (existing.RequestHash.AsSpan().SequenceEqual(hash))
            {
                // El reintento con los mismos datos no es otro hecho (RS-51). La fila se escribió
                // cuando la transferencia se aceptó o se rechazó la primera vez.
                _logger.LogInformation("Transferencia repetida {CorrelationId}", correlationId);
                return new TransferOutcome(existing.StatusCode, existing.ContentType, existing.ResponseJson, Replayed: true, StepUp: false);
            }

            // No se reemplaza el resultado guardado: un reintento con los datos originales sigue valiendo.
            RememberRejection(subject, TransferAudit.ReasonIdempotencyMismatch, now);
            return Rejected(StatusCodes.Status422UnprocessableEntity, ApiProblems.IdempotencyMismatchType, "La clave de idempotencia ya se usó con otros datos.", correlationId, TransferAudit.ReasonIdempotencyMismatch);
        }

        if (existing is not null)
        {
            _database.IdempotencyRecords.Remove(existing);
            await _database.SaveChangesAsync(cancellationToken);
        }

        if (descriptionRejected)
        {
            RememberRejection(subject, TransferAudit.ReasonValidation, now);
            return Rejected(StatusCodes.Status400BadRequest, ApiProblems.ValidationType, "La solicitud no es válida.", correlationId, TransferAudit.ReasonValidation);
        }

        var source = await _database.Accounts.AsNoTracking()
            .SingleOrDefaultAsync(account => account.Id == input.SourceAccountId && account.OwnerSubject == subject, cancellationToken);
        if (source is null)
        {
            // La ruta ya respondió 404 si el origen no es del sujeto. Si la cuenta desaparece
            // entre esa lectura y esta, el rechazo sigue siendo el mismo y también se anota.
            RememberRejection(subject, TransferAudit.ReasonNotFound, now);
            return Rejected(StatusCodes.Status404NotFound, ApiProblems.NotFoundType, "No se encontró la cuenta.", correlationId, TransferAudit.ReasonNotFound);
        }

        if (string.Equals(source.Number, input.DestinationAccountNumber, StringComparison.Ordinal))
        {
            return await StoreRejectionAsync(transaction, subject, key, hash, now, correlationId, StatusCodes.Status422UnprocessableEntity, ApiProblems.SameAccountType, "El origen y el destino son la misma cuenta.", TransferAudit.ReasonSameAccount, cancellationToken);
        }

        var destination = await _database.Accounts.AsNoTracking()
            .SingleOrDefaultAsync(account => account.Number == input.DestinationAccountNumber, cancellationToken);
        if (destination is null)
        {
            return await StoreRejectionAsync(transaction, subject, key, hash, now, correlationId, StatusCodes.Status422UnprocessableEntity, ApiProblems.DestinationUnavailableType, "El destino no está disponible.", TransferAudit.ReasonDestinationUnavailable, cancellationToken);
        }

        var ownAccounts = string.Equals(destination.OwnerSubject, subject, StringComparison.Ordinal);
        if (!ownAccounts)
        {
            var limit = await ThirdPartyLimitAsync(subject, input.AmountCents, now, cancellationToken);
            if (limit == ThirdPartyLimit.PerTransfer)
            {
                return await StoreRejectionAsync(transaction, subject, key, hash, now, correlationId, StatusCodes.Status422UnprocessableEntity, ApiProblems.PerTransferLimitType, "Superas el límite de USD 5.000 por transferencia a un tercero.", TransferAudit.ReasonPerTransferLimit, cancellationToken);
            }

            if (limit == ThirdPartyLimit.Daily)
            {
                return await StoreRejectionAsync(transaction, subject, key, hash, now, correlationId, StatusCodes.Status422UnprocessableEntity, ApiProblems.DailyLimitType, "Superas el límite diario de transferencias a terceros.", TransferAudit.ReasonDailyLimit, cancellationToken);
            }
        }

        if (input.AmountCents > long.MaxValue - destination.BalanceCents)
        {
            // El abono no cabe en el entero. La sentencia de SQLite abortaría y el cliente vería un 500 (RS-26).
            RememberRejection(subject, TransferAudit.ReasonValidation, now);
            return Rejected(StatusCodes.Status400BadRequest, ApiProblems.ValidationType, "La solicitud no es válida.", correlationId, TransferAudit.ReasonValidation);
        }

        // El saldo va antes que el step-up (RS-25: límites y después saldo). USD 1.500 con
        // USD 800 se rechaza por saldo aunque también supere el umbral (US-18 ❌7).
        // La sentencia condicionada sigue siendo la que descuenta (pregunta 9).
        if (source.BalanceCents < input.AmountCents)
        {
            return await StoreRejectionAsync(transaction, subject, key, hash, now, correlationId, StatusCodes.Status422UnprocessableEntity, ApiProblems.InsufficientFundsType, "La cuenta no tiene saldo suficiente.", TransferAudit.ReasonInsufficientFunds, cancellationToken);
        }

        // El 401 no se guarda como resultado de la clave: la misma vuelve con el token nuevo
        // (oidc-client-registration.md §6). Guardarla devolvería siempre el 401 (US-19 ❌5).
        var stepUpUsed = false;
        if (!ownAccounts && await ExceedsStepUpThresholdAsync(subject, input.AmountCents, now, cancellationToken))
        {
            if (!await HasFreshStepUpAsync(subject, key, hash, authTimeUnixSeconds, stepUpId, now, cancellationToken))
            {
                var challenge = await RememberChallengeAsync(subject, key, hash, now, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                // No es un rechazo: la misma operación puede aceptarse con la reautenticación.
                // Anotarla aquí dejaría un fracaso de una transferencia que después se hace (RS-38).
                _logger.LogInformation("Transferencia a la espera de reautenticación {CorrelationId}", correlationId);
                return Rejected(StatusCodes.Status401Unauthorized, ApiProblems.StepUpRequiredType, "Confirma tu identidad para esta transferencia.", correlationId, "step-up-required", stepUp: true, stepUpId: challenge.Id);
            }

            stepUpUsed = true;
        }

        if (!await TryMoveMoneyAsync(source.Id, destination.Id, input.AmountCents, cancellationToken))
        {
            return await StoreRejectionAsync(transaction, subject, key, hash, now, correlationId, StatusCodes.Status422UnprocessableEntity, ApiProblems.InsufficientFundsType, "La cuenta no tiene saldo suficiente.", TransferAudit.ReasonInsufficientFunds, cancellationToken);
        }

        if (stepUpUsed)
        {
            // Después del débito y antes del commit. Si esta inserción pierde, no se confirma
            // la transacción y el dinero vuelve (US-19 ❌11). Si el débito no hubiera pasado,
            // la prueba seguiría libre: no se consume un rechazo.
            if (authTimeUnixSeconds is not long authTime || !await TryConsumeStepUpAsync(subject, authTime, cancellationToken))
            {
                // La prueba ya se usó. Tampoco es un rechazo definitivo: se vuelve a pedir step-up.
                // El id es el del desafío que ya existe, para que la siguiente reautenticación
                // siga ligada a esta operación (T18b).
                var pending = await FindChallengeAsync(subject, key, hash, cancellationToken);
                _logger.LogInformation("Transferencia a la espera de reautenticación {CorrelationId}", correlationId);
                return Rejected(StatusCodes.Status401Unauthorized, ApiProblems.StepUpRequiredType, "Confirma tu identidad para esta transferencia.", correlationId, "step-up-required", stepUp: true, stepUpId: pending?.Id);
            }
        }

        var sourceBalance = await _database.Accounts.AsNoTracking()
            .Where(account => account.Id == source.Id)
            .Select(account => account.BalanceCents)
            .SingleAsync(cancellationToken);
        var destinationBalance = await _database.Accounts.AsNoTracking()
            .Where(account => account.Id == destination.Id)
            .Select(account => account.BalanceCents)
            .SingleAsync(cancellationToken);

        var transferId = Guid.NewGuid();
        var kind = ownAccounts ? Transfer.OwnAccounts : Transfer.ThirdParty;
        _database.Transfers.Add(new Transfer
        {
            Id = transferId,
            OwnerSubject = subject,
            SourceAccountId = source.Id,
            DestinationAccountId = destination.Id,
            AmountCents = input.AmountCents,
            Kind = kind,
            StepUpUsed = stepUpUsed,
            CreatedAt = now,
        });
        _database.Movements.Add(MovementRow(source.Id, now, Movement.Debit, input, destination, sourceBalance));
        _database.Movements.Add(MovementRow(destination.Id, now, Movement.Credit, input, source, destinationBalance));

        var body = JsonSerializer.Serialize(
            new TransferResponse(transferId, source.Id, destination.Number, input.AmountCents, sourceBalance, now, kind, stepUpUsed),
            Json);
        var outcome = new TransferOutcome(StatusCodes.Status201Created, TransferOutcome.Json, body, Replayed: false, StepUp: false);
        _logger.LogInformation("Transferencia aceptada {StepUpUsed} {CorrelationId}", stepUpUsed, correlationId);
        StageDecision(subject, accepted: true, stepUpUsed, reason: null, now);
        return await StoreAsync(transaction, subject, key, hash, now, outcome, correlationId, cancellationToken);
    }

    private async Task<ThirdPartyLimit> ThirdPartyLimitAsync(
        string subject,
        long amountCents,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (amountCents > _options.PerTransferLimitCents)
        {
            return ThirdPartyLimit.PerTransfer;
        }

        var since = now - TransferRules.RollingWindow;
        var spent = await _database.Transfers.AsNoTracking()
            .Where(transfer => transfer.OwnerSubject == subject
                && transfer.Kind == Transfer.ThirdParty
                && transfer.CreatedAt > since)
            .SumAsync(transfer => (long?)transfer.AmountCents, cancellationToken) ?? 0;
        if (spent + amountCents > _options.DailyLimitCents)
        {
            return ThirdPartyLimit.Daily;
        }

        return ThirdPartyLimit.None;
    }

    /// <summary>
    /// El umbral solo suma las transferencias a terceros que no usaron reautenticación (RF-29).
    /// "Superan" es estricto: USD 1.000 justos no piden step-up; un centavo más, sí.
    /// </summary>
    private async Task<bool> ExceedsStepUpThresholdAsync(
        string subject,
        long amountCents,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var since = now - TransferRules.RollingWindow;
        var accumulated = await _database.Transfers.AsNoTracking()
            .Where(transfer => transfer.OwnerSubject == subject
                && transfer.Kind == Transfer.ThirdParty
                && !transfer.StepUpUsed
                && transfer.CreatedAt > since)
            .SumAsync(transfer => (long?)transfer.AmountCents, cancellationToken) ?? 0;
        return accumulated + amountCents > _options.ReauthenticationThresholdCents;
    }

    /// <summary>
    /// La prueba vale si hay un desafío de esta operación, el <c>auth_time</c> es posterior
    /// a ese desafío, tiene menos de 2 minutos, el token trae el id de ese desafío y nadie lo usó.
    /// </summary>
    /// <remarks>
    /// El inicio de sesión no cuenta: su <c>auth_time</c> es anterior al desafío, aunque
    /// la sesión tenga segundos (US-19 ❌9, RS-14). Un <c>auth_time</c> futuro tendría
    /// edad negativa y parecería reciente. A los 2 minutos justos ya venció, igual que
    /// la prueba de passkey del servidor de identidad. Los 2 minutos salen de la
    /// configuración (RS-14); no es un literal.
    /// El id no se compara en tiempo constante: no es un secreto, va en el 401. Lo que
    /// evita es que la reautenticación de otra operación, con un <c>auth_time</c> posterior
    /// a este desafío, lo desbloquee (T18b, RS-18).
    /// </remarks>
    private async Task<bool> HasFreshStepUpAsync(
        string subject,
        Guid key,
        byte[] hash,
        long? authTimeUnixSeconds,
        Guid? stepUpId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (authTimeUnixSeconds is not long authUnix || !TryReadAuthInstant(authUnix, out var authTime))
        {
            return false;
        }

        var challenge = await FindChallengeAsync(subject, key, hash, cancellationToken);
        if (challenge is null || authTime <= challenge.CreatedAt || stepUpId != challenge.Id)
        {
            return false;
        }

        var lifetime = TimeSpan.FromMinutes(_options.ReauthenticationLifetimeMinutes);
        if (authTime > now || authTime <= now - lifetime)
        {
            return false;
        }

        var used = await _database.StepUpConsumptions.AsNoTracking().AnyAsync(
            row => row.OwnerSubject == subject && row.AuthTimeUnixSeconds == authUnix,
            cancellationToken);
        return !used;
    }

    /// <summary>
    /// Anota el desafío la primera vez que esta operación pide reautenticación.
    /// </summary>
    /// <remarks>
    /// La hora no se mueve si el desafío ya existe. Un 401 repetido (doble clic, o el
    /// token viejo que llega después) adelantaría el desafío y la reautenticación que
    /// ya ocurrió dejaría de ser posterior (oidc-client-registration.md §6).
    /// </remarks>
    private async Task<StepUpChallenge> RememberChallengeAsync(
        string subject,
        Guid key,
        byte[] hash,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (await FindChallengeAsync(subject, key, hash, cancellationToken) is { } existing)
        {
            // El id no se rota. Si cada 401 trajera otro, la reautenticación que ya salió
            // con el anterior no coincidiría (oidc-client-registration.md §6).
            return existing;
        }

        var created = new StepUpChallenge
        {
            Id = Guid.NewGuid(),
            OwnerSubject = subject,
            Key = key,
            RequestHash = hash,
            CreatedAt = now,
        };
        _database.StepUpChallenges.Add(created);

        try
        {
            await _database.SaveChangesAsync(cancellationToken);
            return created;
        }
        catch (DbUpdateException)
        {
            // Otra petición de la misma operación insertó el desafío entre el SELECT y el INSERT.
            _database.ChangeTracker.Clear();
        }

        return await FindChallengeAsync(subject, key, hash, cancellationToken)
            ?? throw new InvalidOperationException("No quedó el desafío de step-up.");
    }

    /// <summary>
    /// Inserta el consumo. <c>false</c> si esa pareja ya está, para que la transacción
    /// no se confirme (US-19 ❌8, ❌11).
    /// </summary>
    private async Task<bool> TryConsumeStepUpAsync(
        string subject,
        long authTimeUnixSeconds,
        CancellationToken cancellationToken)
    {
        var used = await _database.StepUpConsumptions.AnyAsync(
            row => row.OwnerSubject == subject && row.AuthTimeUnixSeconds == authTimeUnixSeconds,
            cancellationToken);
        if (used)
        {
            return false;
        }

        var consumption = new StepUpConsumption
        {
            OwnerSubject = subject,
            AuthTimeUnixSeconds = authTimeUnixSeconds,
        };
        _database.StepUpConsumptions.Add(consumption);
        try
        {
            await _database.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // La clave única (sujeto, auth_time) ya tiene fila. El débito todavía no se confirmó.
            _database.Entry(consumption).State = EntityState.Detached;
            return false;
        }
    }

    private async Task<StepUpChallenge?> FindChallengeAsync(
        string subject,
        Guid key,
        byte[] hash,
        CancellationToken cancellationToken)
    {
        // El hash se compara aquí. En el predicado, un byte[] no queda como parámetro
        // de forma uniforme entre proveedores, y la operación tiene pocas filas por clave.
        var rows = await _database.StepUpChallenges
            .Where(row => row.OwnerSubject == subject && row.Key == key)
            .ToListAsync(cancellationToken);
        return rows.FirstOrDefault(row => row.RequestHash.AsSpan().SequenceEqual(hash));
    }

    /// <summary><c>auth_time</c> es un entero de segundos. Otro valor no es una prueba.</summary>
    private static bool TryReadAuthInstant(long unixSeconds, out DateTimeOffset instant)
    {
        instant = default;
        if (unixSeconds < 0)
        {
            return false;
        }

        try
        {
            instant = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>
    /// Descuenta con la condición en la misma sentencia. Si el saldo no alcanza, no se abona
    /// y la transacción guarda solo el rechazo (pregunta 9, RS-28).
    /// </summary>
    private async Task<bool> TryMoveMoneyAsync(Guid sourceId, Guid destinationId, long amountCents, CancellationToken cancellationToken)
    {
        var sourceFirst = sourceId.CompareTo(destinationId) <= 0;
        var first = sourceFirst ? sourceId : destinationId;
        var second = sourceFirst ? destinationId : sourceId;
        await TouchAsync(first, cancellationToken);
        await TouchAsync(second, cancellationToken);

        var debited = await _database.Accounts
            .Where(account => account.Id == sourceId && account.BalanceCents >= amountCents)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(account => account.BalanceCents, account => account.BalanceCents - amountCents),
                cancellationToken);
        if (debited != 1)
        {
            return false;
        }

        var credited = await _database.Accounts
            .Where(account => account.Id == destinationId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(account => account.BalanceCents, account => account.BalanceCents + amountCents),
                cancellationToken);
        if (credited != 1)
        {
            throw new InvalidOperationException("El destino desapareció durante la transferencia.");
        }

        return true;
    }

    /// <summary>
    /// Actualiza la fila sin cambiar el saldo, en orden de id, para que dos transferencias
    /// cruzadas no se bloqueen entre sí en un motor con bloqueo por fila (RS-28).
    /// </summary>
    private Task TouchAsync(Guid accountId, CancellationToken cancellationToken) =>
        _database.Accounts
            .Where(account => account.Id == accountId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(account => account.BalanceCents, account => account.BalanceCents),
                cancellationToken);

    private static Movement MovementRow(
        Guid accountId,
        DateTimeOffset occurredAt,
        string kind,
        TransferInput input,
        Account counterparty,
        long balanceAfterCents) =>
        new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            OccurredAt = occurredAt,
            Kind = kind,
            AmountCents = input.AmountCents,
            CounterpartyMaskedHolder = HolderNames.Mask(counterparty.HolderName),
            CounterpartyAccountLast4 = counterparty.Number[^4..],
            BalanceAfterCents = balanceAfterCents,
            Description = input.Description,
        };

    private async Task EnsureLockRowAsync(string subject, CancellationToken cancellationToken)
    {
        if (await _database.OwnerLocks.AnyAsync(row => row.Subject == subject, cancellationToken))
        {
            return;
        }

        _database.OwnerLocks.Add(new OwnerLock { Subject = subject, Token = 0 });
        try
        {
            await _database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Otra petición del mismo titular creó la fila entre el SELECT y el INSERT.
            _database.ChangeTracker.Clear();
        }
    }

    private Task<TransferOutcome> StoreRejectionAsync(
        IDbContextTransaction transaction,
        string subject,
        Guid key,
        byte[] hash,
        DateTimeOffset now,
        string correlationId,
        int status,
        string type,
        string title,
        string outcome,
        CancellationToken cancellationToken)
    {
        var body = JsonSerializer.Serialize(new ProblemBody(type, title, status, correlationId), Json);
        _logger.LogInformation("Transferencia rechazada {Outcome} {CorrelationId}", outcome, correlationId);
        StageDecision(subject, accepted: false, stepUpUsed: false, reason: outcome, now);
        return StoreAsync(
            transaction,
            subject,
            key,
            hash,
            now,
            new TransferOutcome(status, TransferOutcome.Problem, body, Replayed: false, StepUp: false),
            correlationId,
            cancellationToken);
    }

    private async Task<TransferOutcome> StoreAsync(
        IDbContextTransaction transaction,
        string subject,
        Guid key,
        byte[] hash,
        DateTimeOffset now,
        TransferOutcome outcome,
        string correlationId,
        CancellationToken cancellationToken)
    {
        _database.IdempotencyRecords.Add(new IdempotencyRecord
        {
            Id = Guid.NewGuid(),
            OwnerSubject = subject,
            Key = key,
            RequestHash = hash,
            StatusCode = outcome.StatusCode,
            ContentType = outcome.ContentType,
            ResponseJson = outcome.Body,
            CreatedAt = now,
        });

        // Si el índice único rechaza la clave, esta inserción se revierte con el resto:
        // no queda auditoría de una transferencia que no se confirmó.
        var staged = _database.ChangeTracker.Entries<AuditEvent>()
            .Where(entry => entry.State == EntityState.Added)
            .Select(entry => entry.Entity)
            .ToArray();

        try
        {
            await _database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // El índice único (usuario, clave) ya tiene una fila. No se hace una segunda transferencia.
            return Rejected(StatusCodes.Status409Conflict, ApiProblems.IdempotencyInProgressType, "Esa transferencia todavía se está procesando.", correlationId, "idempotency-in-progress");
        }

        _audit.LogPersisted(staged);
        return outcome;
    }

    private void StageDecision(string subject, bool accepted, bool stepUpUsed, string? reason, DateTimeOffset occurredAt)
    {
        _audit.Stage(new TransferAuditEntry(
            accepted ? TransferAudit.Accepted : TransferAudit.Rejected,
            accepted ? TransferAudit.Success : TransferAudit.Failure,
            subject,
            StepUp: accepted ? (stepUpUsed ? TransferAudit.StepUp : TransferAudit.NoStepUp) : null,
            Reason: reason,
            OccurredAt: occurredAt));
    }

    private void RememberRejection(string subject, string reason, DateTimeOffset occurredAt)
    {
        _pendingAudit = new TransferAuditEntry(
            TransferAudit.Rejected,
            TransferAudit.Failure,
            subject,
            Reason: reason,
            OccurredAt: occurredAt);
    }

    private TransferOutcome Rejected(int status, string type, string title, string correlationId, string outcome, bool stepUp = false, Guid? stepUpId = null)
    {
        if (!stepUp && status != StatusCodes.Status409Conflict)
        {
            _logger.LogInformation("Transferencia rechazada {Outcome} {CorrelationId}", outcome, correlationId);
        }
        else if (status == StatusCodes.Status409Conflict)
        {
            _logger.LogInformation("Transferencia en curso {CorrelationId}", correlationId);
        }

        var body = JsonSerializer.Serialize(new ProblemBody(type, title, status, correlationId), Json);
        return new TransferOutcome(status, TransferOutcome.Problem, body, Replayed: false, stepUp, stepUpId);
    }

    private sealed record ProblemBody(string Type, string Title, int Status, string CorrelationId);

    private enum ThirdPartyLimit
    {
        None,
        PerTransfer,
        Daily,
    }
}
