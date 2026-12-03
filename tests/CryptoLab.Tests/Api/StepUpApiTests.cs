// Reautenticación por monto en la API: desafío, auth_time, id y un solo uso (T15, T18b).
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CryptoLab.Api;
using CryptoLab.Api.Data;
using CryptoLab.Common;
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
        // El segundo 401 es el mismo desafío: si el id cambiara, la reautenticación en curso ya no coincidiría.
        Assert.Equal(ReadStepUpId(first), ReadStepUpId(second));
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
        Guid challengeId;
        using (var client = fixture.Client(Ana))
        {
            var challenged = await PostTransfer(client, source.Id, bruno.Number, "200000", key);
            await AssertStepUp(challenged);
            challengeId = ReadStepUpId(challenged);
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        using var confirmed = fixture.Client(Ana, clock.GetUtcNow().ToUnixTimeSeconds(), challengeId);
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
        Guid firstId;
        Guid secondId;
        using (var client = fixture.Client(Ana))
        {
            var firstChallenge = await PostTransfer(client, source.Id, destination.Number, "200000", firstKey);
            var secondChallenge = await PostTransfer(client, source.Id, destination.Number, "200000", secondKey);
            await AssertStepUp(firstChallenge);
            await AssertStepUp(secondChallenge);
            firstId = ReadStepUpId(firstChallenge);
            secondId = ReadStepUpId(secondChallenge);
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        var authTime = clock.GetUtcNow().ToUnixTimeSeconds();
        // Cada petición trae el id de su propio desafío. El rechazo de la segunda es el
        // auth_time ya consumido, no un id que no coincide (US-19 ❌8).
        using var firstClient = fixture.Client(Ana, authTime, firstId);
        using var secondClient = fixture.Client(Ana, authTime, secondId);
        var first = await PostTransfer(firstClient, source.Id, destination.Number, "200000", firstKey);
        var second = await PostTransfer(secondClient, source.Id, destination.Number, "200000", secondKey);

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
        Guid challengeId;
        using (var client = fixture.Client(Ana))
        {
            var challenged = await PostTransfer(client, source.Id, destination.Number, "200000", key);
            await AssertStepUp(challenged);
            challengeId = ReadStepUpId(challenged);
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        using var confirmed = fixture.Client(Ana, clock.GetUtcNow().ToUnixTimeSeconds(), challengeId);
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
        // Unos segundos después se reenvía la misma clave y los mismos datos, con el id
        // de ese desafío y el mismo auth_time: sigue dentro de los 2 minutos, pero es
        // anterior al desafío y no cuenta. Si solo se mirara la edad, esta segunda pasaría.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        var sessionAuthTime = Noon.AddSeconds(-30).ToUnixTimeSeconds();
        using var client = fixture.Client(Ana, sessionAuthTime);
        var key = Guid.NewGuid();

        var first = await PostTransfer(client, source.Id, destination.Number, "200000", key);
        await AssertStepUp(first);
        clock.Advance(TimeSpan.FromSeconds(5));
        // El segundo intento trae el id de ese desafío. Sigue sin valer: auth_time es anterior.
        using var sameSession = fixture.Client(Ana, sessionAuthTime, ReadStepUpId(first));
        var second = await PostTransfer(sameSession, source.Id, destination.Number, "200000", key);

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
        Guid challengeId;
        using (var client = fixture.Client(Ana))
        {
            var challenged = await PostTransfer(client, source.Id, destination.Number, "200000", key);
            await AssertStepUp(challenged);
            challengeId = ReadStepUpId(challenged);
        }

        var ahead = Noon.AddSeconds(5).ToUnixTimeSeconds();
        using var future = fixture.Client(Ana, ahead, challengeId);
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
        Guid challengeId;
        using (var client = fixture.Client(Ana))
        {
            var challenged = await PostTransfer(client, source.Id, destination.Number, "200000", key);
            await AssertStepUp(challenged);
            challengeId = ReadStepUpId(challenged);
        }

        clock.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1));
        var expiredAuthTime = Noon.AddSeconds(1).ToUnixTimeSeconds();
        using (var expired = fixture.Client(Ana, expiredAuthTime, challengeId))
        {
            var rejected = await PostTransfer(expired, source.Id, destination.Number, "200000", key);
            await AssertStepUp(rejected);
        }

        Assert.Equal(0, fixture.CountTransfers());
        var stillFresh = Noon.AddSeconds(2).ToUnixTimeSeconds();
        using var accepted = fixture.Client(Ana, stillFresh, challengeId);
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
        Guid firstId;
        Guid secondId;
        using (var client = fixture.Client(Ana))
        {
            var firstChallenge = await PostTransfer(client, source.Id, destination.Number, "200000", firstKey);
            var secondChallenge = await PostTransfer(client, source.Id, destination.Number, "200000", secondKey);
            await AssertStepUp(firstChallenge);
            await AssertStepUp(secondChallenge);
            firstId = ReadStepUpId(firstChallenge);
            secondId = ReadStepUpId(secondChallenge);
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        var authTime = clock.GetUtcNow().ToUnixTimeSeconds();
        // Cada una trae el id de su desafío y el mismo auth_time. Las dos serían válidas
        // si el consumo no fuera único (US-19 ❌11).
        using var firstClient = fixture.Client(Ana, authTime, firstId);
        using var secondClient = fixture.Client(Ana, authTime, secondId);
        var responses = await Task.WhenAll(
            PostTransfer(firstClient, source.Id, destination.Number, "200000", firstKey),
            PostTransfer(secondClient, source.Id, destination.Number, "200000", secondKey));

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

    [Fact]
    public async Task CreateTransfer_WithReauthenticationOfAnotherOperation_DoesNotUnlockTheEarlierChallenge()
    {
        // T18b: primero queda el desafío de USD 2.000 a bruno. Después, otro de USD 1.500
        // a carla. La reautenticación trae el id del segundo y un auth_time posterior a los
        // dos. El primero no se desbloquea: el claim no es su id. Sin ese id, el auth_time
        // reciente del segundo abriría también el primero (RS-18). El segundo, con su id, sí.
        var clock = new MutableTimeProvider(Noon);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var bruno = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        var carla = fixture.AddAccount(Carla, Account.Checking, 100_000, "Carla Díaz");
        var earlierKey = Guid.NewGuid();
        var laterKey = Guid.NewGuid();
        Guid earlierId;
        Guid laterId;
        using (var client = fixture.Client(Ana))
        {
            var earlier = await PostTransfer(client, source.Id, bruno.Number, "200000", earlierKey);
            var later = await PostTransfer(client, source.Id, carla.Number, "150000", laterKey);
            await AssertStepUp(earlier);
            await AssertStepUp(later);
            earlierId = ReadStepUpId(earlier);
            laterId = ReadStepUpId(later);
        }

        Assert.NotEqual(earlierId, laterId);
        clock.Advance(TimeSpan.FromSeconds(1));
        var authTime = clock.GetUtcNow().ToUnixTimeSeconds();
        using (var withoutId = fixture.Client(Ana, authTime))
        {
            await AssertStepUp(await PostTransfer(withoutId, source.Id, bruno.Number, "200000", earlierKey));
            await AssertStepUp(await PostTransfer(withoutId, source.Id, carla.Number, "150000", laterKey));
        }

        Assert.Equal(0, fixture.CountTransfers());
        using var confirmed = fixture.Client(Ana, authTime, laterId);
        var blocked = await PostTransfer(confirmed, source.Id, bruno.Number, "200000", earlierKey);
        var accepted = await PostTransfer(confirmed, source.Id, carla.Number, "150000", laterKey);
        var body = await accepted.Content.ReadFromJsonAsync<TransferResponse>();

        await AssertStepUp(blocked);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        Assert.NotNull(body);
        Assert.True(body.StepUpUsed);
        Assert.Equal(5_000_000 - 150_000, fixture.Balance(source.Id));
        Assert.Equal(80_000, fixture.Balance(bruno.Id));
        Assert.Equal(100_000 + 150_000, fixture.Balance(carla.Id));
        Assert.Equal(1, fixture.CountTransfers());
        Assert.Equal(2, fixture.CountStepUpChallenges());
        Assert.Equal(1, fixture.CountStepUpConsumptions());
    }

    private static async Task AssertStepUp(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ApiProblems.StepUpRequiredType, await ProblemType(response));
        var header = response.Headers.WwwAuthenticate.ToString();
        Assert.Contains("insufficient_user_authentication", header, StringComparison.Ordinal);
        Assert.Contains("max_age=0", header, StringComparison.Ordinal);
        Assert.True(StepUpBinding.TryReadChallengeId(header, out _), header);
        Assert.False(response.Headers.Contains("Idempotent-Replayed"));
    }

    private static Guid ReadStepUpId(HttpResponseMessage response)
    {
        var header = response.Headers.WwwAuthenticate.ToString();
        Assert.True(StepUpBinding.TryReadChallengeId(header, out var id), header);
        return id;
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
