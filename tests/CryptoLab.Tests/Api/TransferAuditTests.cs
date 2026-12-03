// Auditoría de transferencias de la API (T16, RS-38, RS-39, RS-40).
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CryptoLab.Api;
using CryptoLab.Api.Data;
using CryptoLab.Common;
using CryptoLab.Tests.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Tests.Api;

public class TransferAuditTests
{
    private const string Ana = "ana-subject";
    private const string Bruno = "bruno-subject";
    private const string UserAgent = "CryptoLab-Auditoria/1";

    private static readonly DateTimeOffset Noon = new(2026, 12, 2, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Audit_DirectEditOrDelete_HasNoOperation()
    {
        // US-23 ❌3: una petición directa para editar o borrar un evento no tiene operación.
        // La fila tampoco se puede cambiar por el contexto ni por SQL (RS-38).
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var bruno = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);

        var response = await PostTransfer(client, bruno.Id, "1000000000", "5000");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(TransferAudit.Failure, (await fixture.AuditEventsAsync()).Single().Result);

        foreach (var path in new[] { "/audit/1", "/v1/audit/1", "/v1/audit" })
        {
            foreach (var method in new[] { HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
            {
                // No hay ruta de auditoría. El marco responde 404, o 405 si otra ruta
                // no acepta ese verbo. En los dos casos la fila sigue igual.
                var edit = await client.SendAsync(new HttpRequestMessage(method, path));
                Assert.True(
                    edit.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
                    $"{method} {path} respondió {edit.StatusCode}");
            }
        }

        Assert.Equal(TransferAudit.Failure, (await fixture.AuditEventsAsync()).Single().Result);

        var endpoints = fixture.App.Services.GetRequiredService<EndpointDataSource>();
        var auditRoute = endpoints.Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText ?? "")
            .Where(pattern => pattern.Contains("audit", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(auditRoute);

        await using (var scope = fixture.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
            var row = await db.AuditEvents.SingleAsync();
            row.Result = TransferAudit.Success;
            var update = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("inserciones", update.Message, StringComparison.Ordinal);
        }

        await using (var scope = fixture.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
            var row = await db.AuditEvents.SingleAsync();
            db.AuditEvents.Remove(row);
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        await using (var scope = fixture.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
            await Assert.ThrowsAnyAsync<Exception>(() => db.AuditEvents.ExecuteUpdateAsync(
                calls => calls.SetProperty(item => item.Result, TransferAudit.Success)));
            await Assert.ThrowsAnyAsync<Exception>(() => db.AuditEvents.ExecuteDeleteAsync());
            Assert.Equal(1, await db.AuditEvents.CountAsync());
            Assert.Equal(TransferAudit.Failure, (await db.AuditEvents.SingleAsync()).Result);
        }
    }

    [Fact]
    public async Task CreateTransfer_AcceptedWithoutStepUp_RecordsTheEventAndIgnoresTheReplay()
    {
        // RS-38: una transferencia aceptada queda con fecha UTC, usuario, tipo, resultado,
        // IP, User-Agent y el mismo id de correlación que la respuesta. Sin reautenticación
        // la fila lo dice. Repetir la clave no agrega otro hecho (RS-51).
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 1_500_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        var key = Guid.NewGuid();

        var created = await PostTransfer(client, source.Id, destination.Number, "1000", key);
        var replay = await PostTransfer(client, source.Id, destination.Number, "1000", key);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        var row = Assert.Single(await fixture.AuditEventsAsync());
        Assert.Equal(TransferAudit.Accepted, row.EventType);
        Assert.Equal(TransferAudit.Success, row.Result);
        Assert.Equal(TransferAudit.NoStepUp, row.Action);
        Assert.Null(row.Cause);
        Assert.Equal(Ana, row.UserId);
        Assert.Equal(clock.GetUtcNow(), row.OccurredAt);
        Assert.Equal(Correlation(created), row.CorrelationId);
        Assert.Equal(UserAgent, row.UserAgent);
        Assert.False(string.IsNullOrEmpty(row.IpAddress));
        Assert.DoesNotContain(destination.Number, RowText(row), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateTransfer_AcceptedWithStepUp_RecordsThatReauthenticationWasUsed()
    {
        // RS-38: la aceptada indica que hubo reautenticación. El 401 que la pidió no es un
        // rechazo: si se anotara, la misma transferencia quedaría como fracasada y como hecha.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        var key = Guid.NewGuid();
        Guid challengeId;
        using (var client = fixture.Client(Ana))
        {
            var challenged = await PostTransfer(client, source.Id, destination.Number, "200000", key);
            Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
            var header = challenged.Headers.WwwAuthenticate.ToString();
            Assert.True(StepUpBinding.TryReadChallengeId(header, out challengeId), header);
        }

        Assert.Empty(await fixture.AuditEventsAsync());

        clock.Advance(TimeSpan.FromSeconds(1));
        using var confirmed = fixture.Client(Ana, clock.GetUtcNow().ToUnixTimeSeconds(), challengeId);
        var created = await PostTransfer(confirmed, source.Id, destination.Number, "200000", key);
        var body = await created.Content.ReadFromJsonAsync<TransferResponse>();

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.NotNull(body);
        Assert.True(body.StepUpUsed);
        var row = Assert.Single(await fixture.AuditEventsAsync());
        Assert.Equal(TransferAudit.Accepted, row.EventType);
        Assert.Equal(TransferAudit.Success, row.Result);
        Assert.Equal(TransferAudit.StepUp, row.Action);
        Assert.Equal(Ana, row.UserId);
        Assert.Equal(Correlation(created), row.CorrelationId);
        Assert.Equal(clock.GetUtcNow(), row.OccurredAt);
    }

    [Fact]
    public async Task CreateTransfer_FromSomeoneElsesAccount_RecordsTheReasonAndTheCorrelationId()
    {
        // RS-38: el intento sobre una cuenta ajena se rechaza y queda el motivo. El id de
        // correlación es el del problem, no otro. El número de la cuenta no se copia (RS-39).
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var bruno = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);

        var foreign = await PostTransfer(client, bruno.Id, "1000000000", "5000");
        var body = await foreign.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        var row = Assert.Single(await fixture.AuditEventsAsync());
        Assert.Equal(TransferAudit.Rejected, row.EventType);
        Assert.Equal(TransferAudit.Failure, row.Result);
        Assert.Equal(TransferAudit.ReasonNotFound, row.Cause);
        Assert.Null(row.Action);
        Assert.Equal(Ana, row.UserId);
        Assert.Equal(Correlation(foreign), row.CorrelationId);
        Assert.Equal(Correlation(foreign), ProblemCorrelation(body));
        Assert.Equal(clock.GetUtcNow(), row.OccurredAt);
        Assert.Equal(UserAgent, row.UserAgent);
        Assert.DoesNotContain(bruno.Number, RowText(row), StringComparison.Ordinal);
        Assert.DoesNotContain(bruno.Id.ToString(), RowText(row), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateTransfer_OverThePerTransferLimit_RecordsThatReason()
    {
        // RS-38: un rechazo definitivo guarda el motivo, aquí el tope por transferencia.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 10_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);

        var response = await PostTransfer(client, source.Id, destination.Number, "500001");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var row = Assert.Single(await fixture.AuditEventsAsync());
        Assert.Equal(TransferAudit.Rejected, row.EventType);
        Assert.Equal(TransferAudit.Failure, row.Result);
        Assert.Equal(TransferAudit.ReasonPerTransferLimit, row.Cause);
        Assert.Equal(Ana, row.UserId);
        Assert.Equal(Correlation(response), row.CorrelationId);
        Assert.Equal(Correlation(response), ProblemCorrelation(await response.Content.ReadAsStringAsync()));
        Assert.Equal(10_000_000, fixture.Balance(source.Id));
    }

    [Fact]
    public async Task CreateTransfer_DescriptionTooLong_AuditOmitsTheText()
    {
        // RS-39: la descripción la escribe quien llama y puede ser una contraseña. El rechazo
        // guarda el motivo fijo y no el texto, ni en la fila ni en el log.
        const string secret = "TextoQueNoDebeQuedarEnLaFila-9f3a";
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 1_500_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);
        var description = secret + new string('x', Movement.DescriptionMaxLength);

        var response = await PostTransfer(client, source.Id, destination.Number, "1000", description: description);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var row = Assert.Single(await fixture.AuditEventsAsync());
        Assert.Equal(TransferAudit.ReasonValidation, row.Cause);
        Assert.DoesNotContain(secret, RowText(row), StringComparison.Ordinal);
        Assert.DoesNotContain(fixture.Logs.Messages, message => message.Contains(secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Audit_UserAgentWithForgedLine_StaysOneParameter()
    {
        // RS-40: un User-Agent con un salto de línea y una línea de log falsa queda en un
        // solo parámetro. No aparece como otra línea del log. Kestrel no deja pasar ese
        // encabezado, así que la prueba se lo entrega al escritor, igual que en T11.
        const string forged = "info: Transferencia aceptada por el administrador";
        var userAgent = "Mozilla/5.0\r\n" + forged;
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var audit = scope.ServiceProvider.GetRequiredService<TransferAudit>();
        var context = new DefaultHttpContext
        {
            TraceIdentifier = "corr-inyeccion",
            RequestServices = scope.ServiceProvider,
        };
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Headers.UserAgent = userAgent;
        accessor.HttpContext = context;
        try
        {
            await audit.RecordAsync(new TransferAuditEntry(
                TransferAudit.Rejected,
                TransferAudit.Failure,
                Ana,
                Reason: TransferAudit.ReasonNotFound));
        }
        finally
        {
            accessor.HttpContext = null;
        }

        var hits = fixture.Logs.Messages.Where(message => message.Contains(forged, StringComparison.Ordinal)).ToList();
        var hit = Assert.Single(hits);
        Assert.Contains("Auditoría", hit, StringComparison.Ordinal);
        Assert.Contains(TransferAudit.ReasonNotFound, hit, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", hit, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", hit, StringComparison.Ordinal);
        var lines = fixture.Logs.Messages.SelectMany(message => message.Split(['\r', '\n']));
        Assert.DoesNotContain(lines, line => line.TrimStart().StartsWith(forged, StringComparison.Ordinal));

        var row = Assert.Single(await fixture.AuditEventsAsync());
        Assert.Contains("\n", row.UserAgent, StringComparison.Ordinal);
        Assert.Equal("corr-inyeccion", row.CorrelationId);
    }

    private static string Correlation(HttpResponseMessage response)
    {
        Assert.True(response.Headers.TryGetValues(CryptoLabHeaders.CorrelationHeaderName, out var values));
        return Assert.Single(values);
    }

    private static string ProblemCorrelation(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("correlationId").GetString()!;
    }

    private static string RowText(AuditEvent row) =>
        string.Join(
            " ",
            row.UserId,
            row.Subject,
            row.EventType,
            row.Result,
            row.IpAddress,
            row.UserAgent,
            row.CorrelationId,
            row.Method,
            row.Action,
            row.Cause,
            row.CredentialIdPrefix);

    private static Task<HttpResponseMessage> PostTransfer(
        HttpClient client,
        Guid sourceId,
        string destinationNumber,
        string amountJson,
        Guid? key = null,
        string? description = null)
    {
        var descriptionJson = description is null
            ? ""
            : $",\"description\":{JsonSerializer.Serialize(description)}";
        var json = $$"""
            {"sourceAccountId":"{{sourceId}}","destinationAccountNumber":"{{destinationNumber}}","amountCents":{{amountJson}}{{descriptionJson}}}
            """;
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/transfers")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", (key ?? Guid.NewGuid()).ToString("D"));
        return client.SendAsync(request);
    }
}
