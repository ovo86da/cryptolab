// Reautenticación por monto en la API: desafío, auth_time y un solo uso (T15).
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CryptoLab.Api;
using CryptoLab.Api.Data;
using CryptoLab.Tests.Identity;

namespace CryptoLab.Tests.Api;

public class StepUpApiTests
{
    private const string Ana = "ana-subject";
    private const string Bruno = "bruno-subject";
    private const string Carla = "carla-subject";

    /// <summary>Mediodía fijo. Las pruebas adelantan este reloj; no esperan dos minutos reales.</summary>
    private static readonly DateTimeOffset Noon = new(2026, 12, 2, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CreateTransfer_WithoutReauthentication_AsksForStepUpAndMovesNothing()
    {
        // US-19 ❌5: quien tiene la sesión de ana manda USD 2.000 a la API sin reautenticarse.
        // La API pide step-up (RFC 9470, max_age=0) y no transfiere. El 401 no queda guardado
        // con la clave: si lo quedara, el reintento con el token nuevo repetiría el rechazo.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);
        var key = Guid.NewGuid();

        var first = await PostTransfer(client, source.Id, destination.Number, "200000", key);
        var second = await PostTransfer(client, source.Id, destination.Number, "200000", key);

        await AssertStepUp(first);
        await AssertStepUp(second);
        Assert.Equal(5_000_000, fixture.Balance(source.Id));
        Assert.Equal(80_000, fixture.Balance(destination.Id));
        Assert.Equal(0, fixture.CountTransfers());
        Assert.Equal(0, fixture.CountIdempotency());
        Assert.Equal(1, fixture.CountStepUpChallenges());
    }

    [Fact]
    public async Task CreateTransfer_AfterReauthentication_RejectsADifferentDestinationOrAmount()
    {
        // US-19 ❌6: ana se reautenticó para USD 2.000 a bruno. La petición que llega con la
        // cuenta de carla, o con otro monto, no coincide con el desafío y no mueve dinero.
        // La original, con los mismos datos, sí: la prueba seguía ligada a esa operación.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var bruno = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        var carla = fixture.AddAccount(Carla, Account.Checking, 100_000, "Carla Díaz");
        var key = Guid.NewGuid();
        using (var client = fixture.Client(Ana))
        {
            var challenged = await PostTransfer(client, source.Id, bruno.Number, "200000", key);
            await AssertStepUp(challenged);
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        using var confirmed = fixture.Client(Ana, clock.GetUtcNow().ToUnixTimeSeconds());
        var otherDestination = await PostTransfer(confirmed, source.Id, carla.Number, "200000", key);
        var otherAmount = await PostTransfer(confirmed, source.Id, bruno.Number, "150000", key);
        var original = await PostTransfer(confirmed, source.Id, bruno.Number, "200000", key);
        var body = await original.Content.ReadFromJsonAsync<TransferResponse>();

        await AssertStepUp(otherDestination);
        await AssertStepUp(otherAmount);
        Assert.Equal(HttpStatusCode.Created, original.StatusCode);
        Assert.NotNull(body);
        Assert.True(body.StepUpUsed);
        Assert.Equal(5_000_000 - 200_000, fixture.Balance(source.Id));
        Assert.Equal(80_000 + 200_000, fixture.Balance(bruno.Id));
        Assert.Equal(100_000, fixture.Balance(carla.Id));
        Assert.Equal(1, fixture.CountTransfers());
        Assert.Equal(1, fixture.CountStepUpConsumptions());
    }

    [Fact]
    public async Task CreateTransfer_SplittingTheAmount_AsksForStepUpOnTheSecond()
    {
        // US-19 ❌7: USD 999 sin reautenticación pasa. Otros USD 999 piden step-up, porque
        // el acumulado de 24 horas supera USD 1.000. Partir el monto no lo evita.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);

        var first = await PostTransfer(client, source.Id, destination.Number, "99900");
        var firstBody = await first.Content.ReadFromJsonAsync<TransferResponse>();
        var second = await PostTransfer(client, source.Id, destination.Number, "99900");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.NotNull(firstBody);
        Assert.False(firstBody.StepUpUsed);
        await AssertStepUp(second);
        Assert.Equal(5_000_000 - 99_900, fixture.Balance(source.Id));
        Assert.Equal(80_000 + 99_900, fixture.Balance(destination.Id));
        Assert.Equal(1, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_AtTheThreshold_DoesNotAskForStepUp()
    {
        // RF-29: pide reautenticación cuando el acumulado supera USD 1.000, no cuando
        // lo iguala. USD 1.000 entra. El centavo siguiente ya no.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);

        var atThreshold = await PostTransfer(client, source.Id, destination.Number, "100000");
        var oneCentOver = await PostTransfer(client, source.Id, destination.Number, "1");

        Assert.Equal(HttpStatusCode.Created, atThreshold.StatusCode);
        await AssertStepUp(oneCentOver);
        Assert.Equal(5_000_000 - 100_000, fixture.Balance(source.Id));
        Assert.Equal(1, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_WithAReauthenticationAlreadyUsed_IsRejected()
    {
        // US-19 ❌8: la reautenticación ya se usó para una transferencia. Presentarla para
        // otra, con su propio desafío anterior a ese auth_time, se rechaza y no mueve dinero.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        var firstKey = Guid.NewGuid();
        var secondKey = Guid.NewGuid();
        using (var client = fixture.Client(Ana))
        {
            await AssertStepUp(await PostTransfer(client, source.Id, destination.Number, "200000", firstKey));
            await AssertStepUp(await PostTransfer(client, source.Id, destination.Number, "200000", secondKey));
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        using var confirmed = fixture.Client(Ana, clock.GetUtcNow().ToUnixTimeSeconds());
        var first = await PostTransfer(confirmed, source.Id, destination.Number, "200000", firstKey);
        var second = await PostTransfer(confirmed, source.Id, destination.Number, "200000", secondKey);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        await AssertStepUp(second);
        Assert.Equal(5_000_000 - 200_000, fixture.Balance(source.Id));
        Assert.Equal(80_000 + 200_000, fixture.Balance(destination.Id));
        Assert.Equal(1, fixture.CountTransfers());
        Assert.Equal(1, fixture.CountStepUpConsumptions());
    }

    [Fact]
    public async Task CreateTransfer_ThatUsedStepUp_DoesNotAddToTheThreshold()
    {
        // RF-29: los USD 2.000 reautenticados no suman. Después entra USD 1.000 sin otra
        // prueba. El siguiente USD 1.000 ya supera el umbral. El consumo va en la misma
        // transacción que el débito (RS-14): si no, este SQL no lo vería.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        var key = Guid.NewGuid();
        using (var client = fixture.Client(Ana))
        {
            await AssertStepUp(await PostTransfer(client, source.Id, destination.Number, "200000", key));
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        using var confirmed = fixture.Client(Ana, clock.GetUtcNow().ToUnixTimeSeconds());
        fixture.Sql.Clear();
        var steppedUp = await PostTransfer(confirmed, source.Id, destination.Number, "200000", key);
        var steppedUpBody = await steppedUp.Content.ReadFromJsonAsync<TransferResponse>();
        using var plain = fixture.Client(Ana);
        var stillUnder = await PostTransfer(plain, source.Id, destination.Number, "100000");
        var over = await PostTransfer(plain, source.Id, destination.Number, "100000");
        var sql = string.Join('\n', fixture.Sql.InTransaction);

        Assert.Equal(HttpStatusCode.Created, steppedUp.StatusCode);
        Assert.NotNull(steppedUpBody);
        Assert.True(steppedUpBody.StepUpUsed);
        Assert.Contains("UPDATE", fixture.Sql.InTransaction[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OwnerLocks", fixture.Sql.InTransaction[0], StringComparison.Ordinal);
        Assert.Contains("StepUpConsumptions", sql, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Created, stillUnder.StatusCode);
        await AssertStepUp(over);
        Assert.Equal(5_000_000 - 200_000 - 100_000, fixture.Balance(source.Id));
        Assert.Equal(2, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_WithASessionJustCreated_StillAsksForStepUp()
    {
        // US-19 ❌9: ana inició sesión hace menos de 2 minutos, como en un phishing con
        // proxy que acaba de robar la sesión. La primera petición crea el desafío.
        // Unos segundos después se reenvía la misma clave, los mismos datos y el mismo
        // token: auth_time sigue dentro de los 2 minutos, pero es anterior al desafío
        // y no cuenta. Si solo se mirara la edad, esta segunda pasaría.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        var sessionAuthTime = Noon.AddSeconds(-30).ToUnixTimeSeconds();
        using var client = fixture.Client(Ana, sessionAuthTime);
        var key = Guid.NewGuid();

        var first = await PostTransfer(client, source.Id, destination.Number, "200000", key);
        clock.Advance(TimeSpan.FromSeconds(5));
        var second = await PostTransfer(client, source.Id, destination.Number, "200000", key);

        await AssertStepUp(first);
        await AssertStepUp(second);
        Assert.Equal(5_000_000, fixture.Balance(source.Id));
        Assert.Equal(80_000, fixture.Balance(destination.Id));
        Assert.Equal(0, fixture.CountTransfers());
        Assert.Equal(0, fixture.CountStepUpConsumptions());
    }

    [Fact]
    public async Task CreateTransfer_WithAnAuthTimeInTheFuture_IsRejected()
    {
        // Un auth_time por delante del reloj de la API tiene edad negativa y parecería
        // recién emitido. El desafío ya existe y la clave es la misma. No se transfiere
        // ni se consume la prueba.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        var key = Guid.NewGuid();
        using (var client = fixture.Client(Ana))
        {
            await AssertStepUp(await PostTransfer(client, source.Id, destination.Number, "200000", key));
        }

        var ahead = Noon.AddSeconds(5).ToUnixTimeSeconds();
        using var future = fixture.Client(Ana, ahead);
        var response = await PostTransfer(future, source.Id, destination.Number, "200000", key);

        await AssertStepUp(response);
        Assert.Equal(5_000_000, fixture.Balance(source.Id));
        Assert.Equal(80_000, fixture.Balance(destination.Id));
        Assert.Equal(0, fixture.CountTransfers());
        Assert.Equal(0, fixture.CountStepUpConsumptions());
    }

    [Fact]
    public async Task CreateTransfer_WhenTheReauthenticationIsTwoMinutesOld_IsRejected()
    {
        // RS-14: la prueba vence a los 2 minutos. Al cumplirse ese plazo ya no sirve,
        // aunque sea posterior al desafío. Un segundo menos todavía entra. Quien guarda
        // el token nuevo no puede usarlo cuando ya pasaron los 2 minutos.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        var key = Guid.NewGuid();
        using (var client = fixture.Client(Ana))
        {
            await AssertStepUp(await PostTransfer(client, source.Id, destination.Number, "200000", key));
        }

        clock.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1));
        var expiredAuthTime = Noon.AddSeconds(1).ToUnixTimeSeconds();
        using (var expired = fixture.Client(Ana, expiredAuthTime))
        {
            var rejected = await PostTransfer(expired, source.Id, destination.Number, "200000", key);
            await AssertStepUp(rejected);
        }

        Assert.Equal(0, fixture.CountTransfers());
        var stillFresh = Noon.AddSeconds(2).ToUnixTimeSeconds();
        using var accepted = fixture.Client(Ana, stillFresh);
        var response = await PostTransfer(accepted, source.Id, destination.Number, "200000", key);
        var body = await response.Content.ReadFromJsonAsync<TransferResponse>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(body);
        Assert.True(body.StepUpUsed);
        Assert.Equal(5_000_000 - 200_000, fixture.Balance(source.Id));
        Assert.Equal(1, fixture.CountStepUpConsumptions());
    }

    [Fact]
    public async Task CreateTransfer_InParallelWithTheSameReauthentication_LetsOnlyOneThrough()
    {
        // US-19 ❌11: las dos transferencias llegan a la vez con la misma reautenticación.
        // Las dos tienen desafío propio, anterior a ese auth_time. Solo una pasa.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        var firstKey = Guid.NewGuid();
        var secondKey = Guid.NewGuid();
        using (var client = fixture.Client(Ana))
        {
            await AssertStepUp(await PostTransfer(client, source.Id, destination.Number, "200000", firstKey));
            await AssertStepUp(await PostTransfer(client, source.Id, destination.Number, "200000", secondKey));
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        using var confirmed = fixture.Client(Ana, clock.GetUtcNow().ToUnixTimeSeconds());
        var responses = await Task.WhenAll(
            PostTransfer(confirmed, source.Id, destination.Number, "200000", firstKey),
            PostTransfer(confirmed, source.Id, destination.Number, "200000", secondKey));

        var created = responses.Where(response => response.StatusCode == HttpStatusCode.Created).ToList();
        Assert.Single(created);
        foreach (var response in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            await AssertStepUp(response);
        }

        Assert.Equal(5_000_000 - 200_000, fixture.Balance(source.Id));
        Assert.Equal(80_000 + 200_000, fixture.Balance(destination.Id));
        Assert.Equal(1, fixture.CountTransfers());
        Assert.Equal(1, fixture.CountStepUpConsumptions());
    }

    private static async Task AssertStepUp(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ApiProblems.StepUpRequiredType, await ProblemType(response));
        var header = response.Headers.WwwAuthenticate.ToString();
        Assert.Contains("insufficient_user_authentication", header, StringComparison.Ordinal);
        Assert.Contains("max_age=0", header, StringComparison.Ordinal);
        Assert.False(response.Headers.Contains("Idempotent-Replayed"));
    }

    private static async Task<HttpResponseMessage> PostTransfer(
        HttpClient client,
        Guid sourceId,
        string destinationNumber,
        string amountJson,
        Guid? key = null)
    {
        var json = $$"""
            {"sourceAccountId":"{{sourceId}}","destinationAccountNumber":"{{destinationNumber}}","amountCents":{{amountJson}}}
            """;
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/transfers")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", (key ?? Guid.NewGuid()).ToString("D"));
        return await client.SendAsync(request);
    }

    private static async Task<string> ProblemType(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("type").GetString()!;
    }
}
