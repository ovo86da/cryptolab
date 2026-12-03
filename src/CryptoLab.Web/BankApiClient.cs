// Cliente de la BFF hacia la API de cuentas. El navegador no ve el access token (RS-20, T18).
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace CryptoLab.Web;

/// <summary>Dirección de la API. En el laboratorio es el puerto fijo del contrato.</summary>
public sealed class BankApiOptions
{
    /// <summary>
    /// Base de <c>openapi.yaml</c> (<c>https://localhost:7103</c>). Las pruebas apuntan
    /// a su propio host. La barra final hace que las rutas relativas no la pisen.
    /// </summary>
    public Uri BaseAddress { get; set; } = new("https://localhost:7103/");
}

/// <summary>Respuesta de la API, o cero si no se pudo llamar.</summary>
/// <param name="Status">Código HTTP. Cero si la API no respondió.</param>
/// <param name="Body">Cuerpo cuando el código es de éxito.</param>
/// <param name="ProblemType">Campo <c>type</c> de un problema (RFC 9457).</param>
/// <param name="Title">Título del problema, ya en español, si vino y es corto.</param>
/// <param name="Authenticate">Cabecera <c>WWW-Authenticate</c>, si vino.</param>
public sealed record BankResult<T>(int Status, T? Body, string? ProblemType, string? Title, string? Authenticate)
{
    /// <summary>La llamada no salió. No se guarda el mensaje de la excepción: puede llevar la URL (RS-56).</summary>
    public static BankResult<T> Unreachable() => new(0, default, null, null, null);

    /// <summary>
    /// El 401 de step-up, no el de un token inválido. El de token no trae
    /// <c>insufficient_user_authentication</c> ni el problema <c>step-up-required</c>
    /// (RFC 9470, openapi.yaml).
    /// </summary>
    public bool IsStepUp =>
        Status == StatusCodes.Status401Unauthorized
        && (ProblemType == StepUpProblem
            || (Authenticate?.Contains("insufficient_user_authentication", StringComparison.Ordinal) ?? false));

    /// <summary>El mismo URI que <c>ApiProblems.StepUpRequiredType</c>. La web no referencia el proyecto de la API.</summary>
    public const string StepUpProblem = "https://cryptolab.test/problems/step-up-required";
}

/// <summary>Cuenta de <c>GET /v1/accounts</c>.</summary>
public sealed record BankAccount(Guid Id, string Number, string Kind, long BalanceCents, string Currency);

/// <summary>Contraparte enmascarada de un movimiento.</summary>
public sealed record BankCounterparty(string MaskedHolder, string AccountLast4);

/// <summary>Movimiento de <c>GET /v1/accounts/{id}/movements</c>.</summary>
public sealed record BankMovement(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Kind,
    long AmountCents,
    BankCounterparty Counterparty,
    long BalanceAfterCents,
    string? Description);

/// <summary>Página de movimientos.</summary>
public sealed record BankMovementPage(IReadOnlyList<BankMovement> Items, int Page, int PageSize, bool HasMore);

/// <summary>Titular enmascarado de <c>GET /v1/recipients/{accountNumber}</c>.</summary>
public sealed record BankRecipient(string AccountNumber, string MaskedHolder);

/// <summary>Resultado de <c>POST /v1/transfers</c>.</summary>
public sealed record BankTransfer(
    Guid TransferId,
    Guid SourceAccountId,
    string DestinationAccountNumber,
    long AmountCents,
    long SourceBalanceAfterCents,
    DateTimeOffset CreatedAt,
    string Kind,
    bool StepUpUsed);

/// <summary>Llama a la API con el access token de la sesión.</summary>
public sealed class BankApiClient(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Cuentas del sujeto del token (RF-25).</summary>
    public Task<BankResult<List<BankAccount>>> ListAccountsAsync(string accessToken, CancellationToken cancellationToken) =>
        SendAsync<List<BankAccount>>(HttpMethod.Get, "v1/accounts", content: null, accessToken, idempotencyKey: null, cancellationToken);

    /// <summary>Historial de una cuenta propia, del más reciente al más antiguo (RF-30).</summary>
    public Task<BankResult<BankMovementPage>> ListMovementsAsync(
        string accessToken,
        Guid accountId,
        int page,
        CancellationToken cancellationToken) =>
        SendAsync<BankMovementPage>(
            HttpMethod.Get,
            "v1/accounts/" + accountId.ToString("D") + "/movements?page=" + page.ToString(System.Globalization.CultureInfo.InvariantCulture) + "&pageSize=20",
            content: null,
            accessToken,
            idempotencyKey: null,
            cancellationToken);

    /// <summary>Titular enmascarado. El límite de frecuencia lo aplica la API (RF-27, RS-33).</summary>
    public Task<BankResult<BankRecipient>> LookupRecipientAsync(
        string accessToken,
        string accountNumber,
        CancellationToken cancellationToken) =>
        SendAsync<BankRecipient>(
            HttpMethod.Get,
            "v1/recipients/" + Uri.EscapeDataString(accountNumber),
            content: null,
            accessToken,
            idempotencyKey: null,
            cancellationToken);

    /// <summary>Alta de la transferencia. La clave es la de la confirmación (RF-28).</summary>
    public Task<BankResult<BankTransfer>> CreateTransferAsync(
        string accessToken,
        Guid idempotencyKey,
        Guid sourceAccountId,
        string destinationAccountNumber,
        long amountCents,
        CancellationToken cancellationToken) =>
        SendAsync<BankTransfer>(
            HttpMethod.Post,
            "v1/transfers",
            JsonContent.Create(
                new TransferBody(sourceAccountId, destinationAccountNumber, amountCents),
                options: Json),
            accessToken,
            idempotencyKey,
            cancellationToken);

    private async Task<BankResult<T>> SendAsync<T>(
        HttpMethod method,
        string path,
        HttpContent? content,
        string accessToken,
        Guid? idempotencyKey,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (idempotencyKey is Guid key)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key.ToString("D"));
        }

        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            var authenticate = response.Headers.WwwAuthenticate.ToString();
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                var body = text.Length == 0 ? default : JsonSerializer.Deserialize<T>(text, Json);
                return new BankResult<T>((int)response.StatusCode, body, null, null, NullIfEmpty(authenticate));
            }

            var problem = TryReadProblem(text);
            return new BankResult<T>(
                (int)response.StatusCode,
                default,
                problem?.Type,
                ShortTitle(problem?.Title),
                NullIfEmpty(authenticate));
        }
        catch (HttpRequestException)
        {
            return BankResult<T>.Unreachable();
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return BankResult<T>.Unreachable();
        }
    }

    private static ProblemBody? TryReadProblem(string text)
    {
        if (text.Length == 0 || text[0] != '{')
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ProblemBody>(text, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Un título largo no es el de la API. No se muestra: podría no ser el mensaje previsto.</summary>
    private static string? ShortTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200)
        {
            return null;
        }

        return title.Trim();
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    private sealed record ProblemBody(string? Type, string? Title);

    private sealed record TransferBody(Guid SourceAccountId, string DestinationAccountNumber, long AmountCents);
}
