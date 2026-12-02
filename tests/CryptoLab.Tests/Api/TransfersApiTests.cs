// Transferencias: validación, límites, carreras e idempotencia (T14).
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CryptoLab.Api;
using CryptoLab.Api.Data;
using CryptoLab.Common;
using CryptoLab.Tests.Identity;

namespace CryptoLab.Tests.Api;

public class TransfersApiTests
{
    private const string Ana = "ana-subject";
    private const string Bruno = "bruno-subject";
    private const string Carla = "carla-subject";

    [Fact]
    public async Task CreateTransfer_FromSomeoneElsesAccount_ChangesNothing()
    {
        // US-18 ❌2: ana cambia el id de origen por el de bruno. La API responde 404, el mismo
        // que si la cuenta no existiera, y no mueve saldo. Un monto inválido tampoco adelanta
        // el 400: el dueño se comprueba antes (RS-25).
        await using var fixture = await ApiFixture.StartAsync();
        var ana = fixture.AddAccount(Ana, Account.Checking, 1_500_000, "Ana López");
        var bruno = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);

        var foreign = await PostTransfer(client, bruno.Id, ana.Number, "5000");
        var foreignBody = await foreign.Content.ReadAsStringAsync();
        var missing = await PostTransfer(client, Guid.NewGuid(), ana.Number, "5000");
        var missingBody = await missing.Content.ReadAsStringAsync();
        var foreignWithBadAmount = await PostTransfer(client, bruno.Id, ana.Number, "50.5");

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(ProblemShape(missingBody), ProblemShape(foreignBody));
        Assert.Equal(ApiProblems.NotFoundType, ProblemShape(foreignBody).Type);
        Assert.Equal(HttpStatusCode.NotFound, foreignWithBadAmount.StatusCode);
        Assert.DoesNotContain(bruno.Number, foreignBody, StringComparison.Ordinal);
        Assert.Equal(1_500_000, fixture.Balance(ana.Id));
        Assert.Equal(80_000, fixture.Balance(bruno.Id));
        Assert.Equal(0, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_SkippingTheUi_IsRejected()
    {
        // US-18 ❌3: la petición no pasa por la interfaz. Sin clave, con un destino que no
        // son diez dígitos, con un campo de más o con una descripción de 141 caracteres,
        // la API la rechaza y el saldo queda igual.
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount(Ana, Account.Checking, 1_500_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);

        var missingKey = await PostRaw(
            client,
            $$"""{"sourceAccountId":"{{source.Id}}","destinationAccountNumber":"{{destination.Number}}","amountCents":5000}""",
            null);
        var shortNumber = await PostTransfer(client, source.Id, "12345", "5000");
        var extra = await PostRaw(
            client,
            $$"""{"sourceAccountId":"{{source.Id}}","destinationAccountNumber":"{{destination.Number}}","amountCents":5000,"note":"x"}""",
            Guid.NewGuid());
        var longDescription = await PostTransfer(
            client,
            source.Id,
            destination.Number,
            "5000",
            description: new string('a', Movement.DescriptionMaxLength + 1));

        Assert.Equal(HttpStatusCode.BadRequest, missingKey.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, shortNumber.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, extra.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, longDescription.StatusCode);
        Assert.Equal(ApiProblems.ValidationType, await ProblemType(longDescription));
        Assert.Equal(1_500_000, fixture.Balance(source.Id));
        Assert.Equal(80_000, fixture.Balance(destination.Id));
        Assert.Equal(0, fixture.CountTransfers());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("50.5")]
    [InlineData("100.00")]
    [InlineData("1e5")]
    [InlineData("1E5")]
    [InlineData("9223372036854775808")]
    public async Task CreateTransfer_AmountTheDeserializerRejects_Returns400(string amountJson)
    {
        // US-18 ❌4: 0, negativo, decimales, notación científica o un entero que no cabe en long.
        // JsonSerializer.Deserialize<long> lanza JsonException con 50.5 y con 1e5 (System.Text.Json,
        // .NET 10); TryGetInt64 también devuelve false. No se redondea ni se lee como double.
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount(Ana, Account.Checking, 1_500_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);

        var response = await PostTransfer(client, source.Id, destination.Number, amountJson);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ApiProblems.ValidationType, await ProblemType(response));
        Assert.Equal(1_500_000, fixture.Balance(source.Id));
        Assert.Equal(80_000, fixture.Balance(destination.Id));
        Assert.Equal(0, fixture.CountTransfers());
    }

    [Fact]
    public void JsonSerializer_RejectsDecimalAndScientificNotationForInt64()
    {
        // US-18 ❌4, por verificar en T14. La fuente es System.Text.Json en el runtime de la prueba.
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<long>("50.5"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<long>("1e5"));
        Assert.False(JsonDocument.Parse("50.5").RootElement.TryGetInt64(out _));
        Assert.False(JsonDocument.Parse("1e5").RootElement.TryGetInt64(out _));
        Assert.Equal(100_000, JsonSerializer.Deserialize<long>("100000"));
    }

    [Fact]
    public async Task CreateTransfer_ComparesTheBalanceAsANumber()
    {
        // US-18 ❌5: saldo USD 100,00 y transferencia de USD 20,00. Como texto, "2000" > "10000"
        // y "20.00" > "100.00", y las dos se rechazarían. El débito exige BalanceCents >= monto
        // en la misma sentencia, y la comparación es numérica: pasa y quedan USD 80,00.
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount(Ana, Account.Checking, 10_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);

        var response = await PostTransfer(client, source.Id, destination.Number, "2000");
        var body = await response.Content.ReadFromJsonAsync<TransferResponse>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(body);
        Assert.Equal(8_000, body.SourceBalanceAfterCents);
        Assert.Equal(8_000, fixture.Balance(source.Id));
        Assert.Equal(82_000, fixture.Balance(destination.Id));
        Assert.Equal("third-party", body.Kind);
        Assert.False(body.StepUpUsed);
    }

    [Fact]
    public async Task CreateTransfer_AboveFiveThousandToAThirdParty_IsRejected()
    {
        // US-18 ❌6: USD 6.000 supera el máximo por operación aunque el saldo alcance y aunque
        // también superaría el umbral. El límite de RS-27 se responde antes que el step-up.
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount(Ana, Account.Checking, 2_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);

        var response = await PostTransfer(client, source.Id, destination.Number, "600000");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(ApiProblems.PerTransferLimitType, await ProblemType(response));
        Assert.Equal(2_000_000, fixture.Balance(source.Id));
        Assert.Equal(80_000, fixture.Balance(destination.Id));
        Assert.Equal(0, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_WithoutEnoughBalance_IsRejectedAndReplayed()
    {
        // US-18 ❌7: bruno tiene USD 800 y pide USD 1.500. No se toca el saldo.
        // La misma clave devuelve ese rechazo sin volver a evaluar (RS-29, US-20 punto 2):
        // aunque después hubiera saldo, el resultado guardado no cambia.
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        var destination = fixture.AddAccount(Ana, Account.Checking, 1_500_000, "Ana López");
        using var client = fixture.Client(Bruno);
        var key = Guid.NewGuid();

        var first = await PostTransfer(client, source.Id, destination.Number, "150000", key);
        var firstBody = await first.Content.ReadAsStringAsync();
        using var scope = fixture.App.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
        var account = database.Accounts.Single(item => item.Id == source.Id);
        account.BalanceCents = 2_000_000;
        database.SaveChanges();

        var replay = await PostTransfer(client, source.Id, destination.Number, "150000", key);
        var replayBody = await replay.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, first.StatusCode);
        Assert.Equal(ApiProblems.InsufficientFundsType, ProblemShape(firstBody).Type);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, replay.StatusCode);
        Assert.Equal(firstBody, replayBody);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(2_000_000, fixture.Balance(source.Id));
        Assert.Equal(1_500_000, fixture.Balance(destination.Id));
        Assert.Equal(0, fixture.CountTransfers());
    }

    [Fact]
    public async Task LookupRecipient_AfterTenPerMinute_StopsAndStaysGeneric()
    {
        // US-18 ❌8: ana consulta números seguidos, existan o no. A la 11 el limitador de
        // ASP.NET Core responde 429 con Retry-After y no muestra otro titular. Un número
        // que no existe tiene el mismo problema que otro, sin el nombre. La cuota es por
        // usuario: bruno todavía puede consultar, y un 401 no la gasta.
        await using var fixture = await ApiFixture.StartAsync();
        var bruno = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var anon = fixture.ClientWithoutToken();
        using var ana = fixture.Client(Ana);
        using var brunoClient = fixture.Client(Bruno);

        var anonymous = await anon.GetAsync($"/v1/recipients/{bruno.Number}");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var first = await ana.GetAsync($"/v1/recipients/{bruno.Number}");
        var firstBody = await first.Content.ReadAsStringAsync();
        var missingA = ProblemShape(await (await ana.GetAsync("/v1/recipients/1111111111")).Content.ReadAsStringAsync());
        var missingOneBody = await (await ana.GetAsync("/v1/recipients/1111111111")).Content.ReadAsStringAsync();
        var missingB = ProblemShape(await (await ana.GetAsync("/v1/recipients/2222222222")).Content.ReadAsStringAsync());
        for (var i = 0; i < CryptoLabOptions.DesignRecipientLookupsPerMinute - 4; i++)
        {
            var response = await ana.GetAsync($"/v1/recipients/{bruno.Number}");
            Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
        }

        var eleventh = await ana.GetAsync($"/v1/recipients/{bruno.Number}");
        var eleventhBody = await eleventh.Content.ReadAsStringAsync();
        var brunoLookup = await brunoClient.GetFromJsonAsync<RecipientResponse>($"/v1/recipients/{bruno.Number}");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var seen = JsonSerializer.Deserialize<RecipientResponse>(firstBody, JsonSerializerOptions.Web);
        Assert.NotNull(seen);
        Assert.Equal(bruno.Number, seen.AccountNumber);
        Assert.Equal("Br*** T.", seen.MaskedHolder);
        Assert.DoesNotContain("Bruno", firstBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Torres", firstBody, StringComparison.Ordinal);
        Assert.DoesNotContain("1111111111", missingOneBody, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.TooManyRequests, eleventh.StatusCode);
        Assert.Equal(ApiProblems.TooManyRequestsType, ProblemShape(eleventhBody).Type);
        Assert.DoesNotContain("Br***", eleventhBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Bruno", eleventhBody, StringComparison.Ordinal);
        Assert.True(eleventh.Headers.TryGetValues("Retry-After", out var retry));
        Assert.True(int.TryParse(retry!.Single(), out var seconds) && seconds >= 0);
        Assert.Equal(missingA, missingB);
        Assert.Equal(ApiProblems.DestinationUnavailableType, missingA.Type);
        Assert.Equal(404, missingA.Status);
        Assert.NotNull(brunoLookup);
        Assert.Equal("Br*** T.", brunoLookup.MaskedHolder);
    }

    [Fact]
    public async Task CreateTransfer_OverTheDailyWindow_RejectsTheThird()
    {
        // US-18 ❌13: USD 6.000 se rechaza por operación. De tres de USD 4.000, la tercera
        // se rechaza por el diario. Entre medias, USD 6.000 entre cuentas propias no consume
        // ese diario (RF-26). El umbral de esta prueba es USD 9.000, por debajo del diario:
        // con el de USD 1.000, USD 4.000 pediría reautenticación (T15) y no se vería el diario.
        await using var fixture = await ApiFixture.StartAsync(configureValues: values =>
            values["CryptoLab:ReauthenticationThresholdCents"] = "900000");
        var checking = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var savings = fixture.AddAccount(Ana, Account.Savings, 5_000_000, "Ana López");
        var bruno = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);

        var own = await PostTransfer(client, checking.Id, savings.Number, "600000");
        var overOperation = await PostTransfer(client, checking.Id, bruno.Number, "600000");
        var first = await PostTransfer(client, checking.Id, bruno.Number, "400000");
        var second = await PostTransfer(client, savings.Id, bruno.Number, "400000");
        var third = await PostTransfer(client, checking.Id, bruno.Number, "400000");

        Assert.Equal(HttpStatusCode.Created, own.StatusCode);
        Assert.Equal(ApiProblems.PerTransferLimitType, await ProblemType(overOperation));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, third.StatusCode);
        Assert.Equal(ApiProblems.DailyLimitType, await ProblemType(third));
        Assert.Equal(5_000_000 - 600_000 - 400_000, fixture.Balance(checking.Id));
        Assert.Equal(5_000_000 + 600_000 - 400_000, fixture.Balance(savings.Id));
        Assert.Equal(80_000 + 800_000, fixture.Balance(bruno.Id));
        Assert.Equal(3, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_AcrossMidnight_SharesTheSlidingWindow()
    {
        // US-18 ❌13: una transferencia a las 23:59 y otra a las 00:01 cuentan juntas.
        // Si la ventana fuera el día calendario, la segunda entraría sola.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 23, 59, 0, TimeSpan.Zero));
        await using var fixture = await ApiFixture.StartAsync(
            clock: clock,
            configureValues: values => values["CryptoLab:ReauthenticationThresholdCents"] = "900000");
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);

        // USD 4.000 antes de medianoche y otra después siguen en la misma ventana.
        // La tercera pasa de USD 10.000. Si la ventana fuera el día calendario, esa
        // tercera solo vería las de después de medianoche (USD 8.000) y entraría.
        var beforeMidnight = await PostTransfer(client, source.Id, destination.Number, "400000");
        clock.Advance(TimeSpan.FromMinutes(2));
        var afterMidnight = await PostTransfer(client, source.Id, destination.Number, "400000");
        var over = await PostTransfer(client, source.Id, destination.Number, "400000");

        Assert.Equal(HttpStatusCode.Created, beforeMidnight.StatusCode);
        Assert.Equal(HttpStatusCode.Created, afterMidnight.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, over.StatusCode);
        Assert.Equal(ApiProblems.DailyLimitType, await ProblemType(over));
        Assert.Equal(5_000_000 - 800_000, fixture.Balance(source.Id));
        Assert.Equal(2, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_ToTheSameAccount_IsRejected()
    {
        // US-17 ❌3: el origen y el destino son la misma cuenta. No hay movimiento.
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount(Ana, Account.Checking, 1_500_000, "Ana López");
        using var client = fixture.Client(Ana);
        var key = Guid.NewGuid();

        var response = await PostTransfer(client, source.Id, source.Number, "100", key);
        var again = await PostTransfer(client, source.Id, source.Number, "100", key);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(ApiProblems.SameAccountType, await ProblemType(response));
        Assert.Equal("true", again.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(1_500_000, fixture.Balance(source.Id));
        Assert.Equal(0, fixture.CountTransfers());
        Assert.Equal(0, fixture.CountMovements(source.Id));
    }

    [Fact]
    public async Task CreateTransfer_BetweenOwnAccounts_WithoutBalance_IsInsufficientFunds()
    {
        // US-17 ❌2: el ahorro tiene USD 5.000 y se piden USD 5.000,01. Es más que el tope
        // a terceros, pero entre cuentas propias ese tope no existe: el rechazo es el saldo.
        await using var fixture = await ApiFixture.StartAsync();
        var savings = fixture.AddAccount(Ana, Account.Savings, 500_000, "Ana López");
        var checking = fixture.AddAccount(Ana, Account.Checking, 1_500_000, "Ana López");
        using var client = fixture.Client(Ana);

        var response = await PostTransfer(client, savings.Id, checking.Number, "500001");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(ApiProblems.InsufficientFundsType, await ProblemType(response));
        Assert.Equal(500_000, fixture.Balance(savings.Id));
        Assert.Equal(1_500_000, fixture.Balance(checking.Id));
        Assert.Equal(0, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_SameKeyWhileTheFirstIsOpen_Returns409()
    {
        // US-20 ❌3: doble clic. La segunda llega con la misma clave mientras la primera
        // sigue en curso y recibe 409, sin otro movimiento. Al terminar, repetir la clave
        // devuelve el resultado guardado.
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount(Ana, Account.Checking, 1_500_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);
        var key = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waits = 0;
        fixture.InFlight.Hold(cancellationToken =>
        {
            if (Interlocked.Increment(ref waits) > 1)
            {
                return Task.CompletedTask;
            }

            entered.TrySetResult();
            return release.Task.WaitAsync(cancellationToken);
        });

        var first = PostTransfer(client, source.Id, destination.Number, "5000", key);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = await PostTransfer(client, source.Id, destination.Number, "5000", key);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(ApiProblems.IdempotencyInProgressType, await ProblemType(second));
        release.TrySetResult();
        var completed = await first;
        fixture.InFlight.Hold(null);
        var replay = await PostTransfer(client, source.Id, destination.Number, "5000", key);

        Assert.Equal(HttpStatusCode.Created, completed.StatusCode);
        Assert.False(completed.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(await completed.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Equal(1_500_000 - 5_000, fixture.Balance(source.Id));
        Assert.Equal(80_000 + 5_000, fixture.Balance(destination.Id));
        Assert.Equal(1, fixture.CountTransfers());
        Assert.Equal(1, fixture.CountMovements(source.Id));
        Assert.Equal(1, fixture.CountMovements(destination.Id));
    }

    [Fact]
    public async Task CreateTransfer_SameKeyWithAnotherAmount_IsRejected()
    {
        // US-20 ❌4: la clave ya se usó para USD 50. Con USD 500 se rechaza y el primer
        // resultado sigue guardado: repetir USD 50 no crea otro movimiento.
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount(Ana, Account.Checking, 1_500_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);
        var key = Guid.NewGuid();

        var first = await PostTransfer(client, source.Id, destination.Number, "5000", key);
        var mismatch = await PostTransfer(client, source.Id, destination.Number, "50000", key);
        var replay = await PostTransfer(client, source.Id, destination.Number, "5000", key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);
        Assert.Equal(ApiProblems.IdempotencyMismatchType, await ProblemType(mismatch));
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(1_500_000 - 5_000, fixture.Balance(source.Id));
        Assert.Equal(1, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_KeyUsedBySomeoneElse_IsANewTransfer()
    {
        // US-20 ❌5: bruno envía la clave de ana. Es una clave nueva suya y no recibe
        // el resultado de ana. El saldo de ana no vuelve a moverse.
        await using var fixture = await ApiFixture.StartAsync();
        var ana = fixture.AddAccount(Ana, Account.Checking, 1_500_000, "Ana López");
        var bruno = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        var carla = fixture.AddAccount(Carla, Account.Savings, 100_000, "Carla Núñez");
        using var anaClient = fixture.Client(Ana);
        using var brunoClient = fixture.Client(Bruno);
        var key = Guid.NewGuid();

        var anas = await PostTransfer(anaClient, ana.Id, bruno.Number, "5000", key);
        var anasBody = await anas.Content.ReadFromJsonAsync<TransferResponse>();
        var brunos = await PostTransfer(brunoClient, bruno.Id, carla.Number, "1000", key);
        var brunosBody = await brunos.Content.ReadFromJsonAsync<TransferResponse>();

        Assert.Equal(HttpStatusCode.Created, anas.StatusCode);
        Assert.Equal(HttpStatusCode.Created, brunos.StatusCode);
        Assert.NotNull(anasBody);
        Assert.NotNull(brunosBody);
        Assert.NotEqual(anasBody.TransferId, brunosBody.TransferId);
        Assert.Equal(1_000, brunosBody.AmountCents);
        Assert.False(brunos.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(1_500_000 - 5_000, fixture.Balance(ana.Id));
        Assert.Equal(80_000 + 5_000 - 1_000, fixture.Balance(bruno.Id));
        Assert.Equal(100_000 + 1_000, fixture.Balance(carla.Id));
        Assert.Equal(2, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_SameKeyExpiresAfterTwentyFourHours()
    {
        // RS-29: a las 24 horas la clave deja de devolver el resultado anterior.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(Ana, Account.Checking, 1_500_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);
        var key = Guid.NewGuid();

        var first = await PostTransfer(client, source.Id, destination.Number, "5000", key);
        clock.Advance(TransferRules.RollingWindow);
        var again = await PostTransfer(client, source.Id, destination.Number, "6000", key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        Assert.False(again.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(1_500_000 - 11_000, fixture.Balance(source.Id));
        Assert.Equal(2, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_TenParallelDebits_LeaveTheBalanceAtZero()
    {
        // US-20 ❌6: la corriente de carla tiene USD 100 y llegan 10 transferencias de USD 20
        // a la vez, con claves distintas. Pasan exactamente 5. El saldo queda en 0, nunca negativo.
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount(Carla, Account.Checking, 10_000, "Carla Núñez");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Carla);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => PostTransfer(client, source.Id, destination.Number, "2000")));

        var created = responses.Count(response => response.StatusCode == HttpStatusCode.Created);
        var rejected = responses.Count(response => response.StatusCode == HttpStatusCode.UnprocessableEntity);
        Assert.Equal(5, created);
        Assert.Equal(5, rejected);
        foreach (var response in responses.Where(response => response.StatusCode == HttpStatusCode.UnprocessableEntity))
        {
            Assert.Equal(ApiProblems.InsufficientFundsType, await ProblemType(response));
        }

        Assert.Equal(0, fixture.Balance(source.Id));
        Assert.Equal(80_000 + 10_000, fixture.Balance(destination.Id));
        Assert.Equal(5, fixture.CountTransfers());
        Assert.All(responses, response => Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode));
    }

    [Fact]
    public async Task CreateTransfer_ParallelRequests_StopAtTheDailyLimit()
    {
        // US-20 ❌7: desde las dos cuentas de ana llegan a la vez transferencias que juntas
        // superan USD 10.000. Solo pasan las que caben. El umbral está alto, por debajo del
        // diario, para que esta carrera sea la del límite y no la del step-up.
        await using var fixture = await ApiFixture.StartAsync(configureValues: values =>
            values["CryptoLab:ReauthenticationThresholdCents"] = "900000");
        var checking = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var savings = fixture.AddAccount(Ana, Account.Savings, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);
        Guid[] sources = [checking.Id, savings.Id, checking.Id, savings.Id, checking.Id, savings.Id];

        var responses = await Task.WhenAll(
            sources.Select(source => PostTransfer(client, source, destination.Number, "400000")));

        var created = responses.Count(response => response.StatusCode == HttpStatusCode.Created);
        Assert.Equal(2, created);
        foreach (var response in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal(ApiProblems.DailyLimitType, await ProblemType(response));
        }

        var spent = (5_000_000 - fixture.Balance(checking.Id)) + (5_000_000 - fixture.Balance(savings.Id));
        Assert.Equal(800_000, spent);
        Assert.Equal(80_000 + 800_000, fixture.Balance(destination.Id));
        Assert.True(fixture.Balance(checking.Id) >= 0);
        Assert.True(fixture.Balance(savings.Id) >= 0);
        Assert.Equal(2, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_ParallelRequests_LetAtMostOneThroughWithoutStepUp()
    {
        // US-20 ❌8: varias de USD 600 sin reautenticación llegan a la vez. El umbral es
        // USD 1.000, así que como máximo una pasa. El resto pide step-up y no mueve dinero.
        // Ninguna trae un auth_time posterior a su desafío, así que la clave no queda
        // guardada como resultado: T15 la aceptaría si el token fuera nuevo.
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount(Ana, Account.Checking, 5_000_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => PostTransfer(client, source.Id, destination.Number, "60000")));

        var created = responses.Where(response => response.StatusCode == HttpStatusCode.Created).ToList();
        Assert.Single(created);
        foreach (var response in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal(ApiProblems.StepUpRequiredType, await ProblemType(response));
            Assert.Contains("insufficient_user_authentication", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
            Assert.Contains("max_age=0", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal(5_000_000 - 60_000, fixture.Balance(source.Id));
        Assert.Equal(80_000 + 60_000, fixture.Balance(destination.Id));
        Assert.Equal(1, fixture.CountTransfers());
    }

    [Fact]
    public async Task CreateTransfer_ThatSucceeds_UpdatesTheOwnerLockBeforeAnyOtherCommand()
    {
        // RS-28. BEGIN IMMEDIATE ya bloquea toda la base de SQLite, así que quitar el
        // UPDATE de OwnerLocks deja las carreras en verde. La primera sentencia después
        // del BEGIN tiene que ser ese UPDATE: es la fila de bloqueo del titular.
        var commands = await CommandsOfASuccessfulThirdPartyTransfer();

        Assert.NotEmpty(commands);
        Assert.Contains("UPDATE", commands[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OwnerLocks", commands[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateTransfer_ThatSucceeds_DebitsWithTheBalanceInTheSameStatement()
    {
        // Pregunta 9. La comprobación en memoria del saldo no reemplaza la condición:
        // el UPDATE que descuenta Accounts lleva "BalanceCents >= " en la misma sentencia.
        // Sin ella, esta prueba falla aunque el saldo final siga siendo el correcto.
        var commands = await CommandsOfASuccessfulThirdPartyTransfer();
        var debit = commands.FirstOrDefault(IsConditionalDebit);

        Assert.True(debit is not null, string.Join("\n---\n", commands));
        Assert.Contains(">=", debit, StringComparison.Ordinal);
    }

    private static bool IsConditionalDebit(string sql) =>
        sql.Contains("UPDATE", StringComparison.OrdinalIgnoreCase)
        && sql.Contains("Accounts", StringComparison.Ordinal)
        && sql.Contains("BalanceCents", StringComparison.Ordinal)
        && sql.Contains(">=", StringComparison.Ordinal);

    private static async Task<IReadOnlyList<string>> CommandsOfASuccessfulThirdPartyTransfer()
    {
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount(Ana, Account.Checking, 10_000, "Ana López");
        var destination = fixture.AddAccount(Bruno, Account.Checking, 80_000, "Bruno Torres");
        using var client = fixture.Client(Ana);
        fixture.Sql.Clear();

        var response = await PostTransfer(client, source.Id, destination.Number, "2000");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(8_000, fixture.Balance(source.Id));
        return fixture.Sql.InTransaction;
    }

    private static async Task<HttpResponseMessage> PostTransfer(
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
        return await PostRaw(client, json, key ?? Guid.NewGuid());
    }

    private static async Task<HttpResponseMessage> PostRaw(HttpClient client, string json, Guid? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/transfers")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (key is Guid id && id != Guid.Empty)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", id.ToString("D"));
        }

        return await client.SendAsync(request);
    }

    private static async Task<string> ProblemType(HttpResponseMessage response) =>
        (await ProblemOf(response)).Type;

    private static async Task<(string Type, string Title, int Status)> ProblemOf(HttpResponseMessage response) =>
        ProblemShape(await response.Content.ReadAsStringAsync());

    private static (string Type, string Title, int Status) ProblemShape(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return (
            root.GetProperty("type").GetString()!,
            root.GetProperty("title").GetString()!,
            root.GetProperty("status").GetInt32());
    }
}
