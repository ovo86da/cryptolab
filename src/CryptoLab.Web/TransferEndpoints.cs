// Confirmación y alta de transferencias en la BFF (T18). El POST lleva antiforgery:
// el circuito de Blazor no comprueba el origen de la conexión (RS-53).
using System.Globalization;
using CryptoLab.Common;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace CryptoLab.Web;

/// <summary>Formularios de transferencia: resumen, confirmación y repetición tras el step-up.</summary>
public static class TransferEndpoints
{
    /// <summary>Publica los POST. Las pantallas son páginas de Blazor estáticas.</summary>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // La ruta no es la de la página: si coincidieran, el POST sería ambiguo y respondería 500.
        app.MapPost("/transfers/own/preview", PreviewOwn)
            .RequireAuthorization()
            .WithMetadata(new RequireAntiforgeryTokenAttribute());
        app.MapPost("/transfers/third-party/preview", PreviewThirdParty)
            .RequireAuthorization()
            .WithMetadata(new RequireAntiforgeryTokenAttribute());
        app.MapPost("/transfers", Confirm)
            .RequireAuthorization()
            .WithMetadata(new RequireAntiforgeryTokenAttribute());
    }

    private static async Task<IResult> PreviewOwn(
        HttpContext http,
        BankApiClient bank,
        CancellationToken cancellationToken)
    {
        var form = await http.Request.ReadFormAsync(cancellationToken);
        if (!Guid.TryParse(form["sourceAccountId"], out var sourceId)
            || !Guid.TryParse(form["destinationAccountId"], out var destinationId)
            || sourceId == destinationId)
        {
            return Back("/transfers/own", "accounts");
        }

        if (!MoneyText.TryParse(form["amount"], out var amountCents))
        {
            return Back("/transfers/own", "amount");
        }

        var token = await AccessTokenAsync(http);
        if (token is null)
        {
            return Back("/transfers/own", "session");
        }

        var accounts = await bank.ListAccountsAsync(token, cancellationToken);
        if (accounts.Status == 0)
        {
            return Back("/transfers/own", "bank");
        }

        if (accounts.Body is null)
        {
            return Back("/transfers/own", "session");
        }

        var source = accounts.Body.FirstOrDefault(account => account.Id == sourceId);
        var destination = accounts.Body.FirstOrDefault(account => account.Id == destinationId);
        if (source is null || destination is null || !BankText.IsAccountNumber(destination.Number))
        {
            // El id no está en la lista de esta persona. No se reenvía a la API (RS-25).
            return Back("/transfers/own", "accounts");
        }

        var draft = new TransferDraft(
            Guid.NewGuid(),
            source.Id,
            destination.Number,
            amountCents,
            BankText.AccountLabel(source.Kind, source.Number),
            BankText.AccountLabel(destination.Kind, destination.Number),
            MaskedHolder: null,
            OwnAccounts: true);
        if (!await TransferSession.SaveDraftAsync(http, draft))
        {
            return Back("/transfers/own", "session");
        }

        return Results.Redirect("/transfers/confirm");
    }

    private static async Task<IResult> PreviewThirdParty(
        HttpContext http,
        BankApiClient bank,
        CancellationToken cancellationToken)
    {
        var form = await http.Request.ReadFormAsync(cancellationToken);
        if (!Guid.TryParse(form["sourceAccountId"], out var sourceId))
        {
            return Back("/transfers/third-party", "source");
        }

        var destinationNumber = form["destinationAccountNumber"].ToString().Trim();
        if (!BankText.IsAccountNumber(destinationNumber))
        {
            // Mismo texto que si el número no existe: el formato no confirma cómo son (RS-33).
            return Back("/transfers/third-party", "destination");
        }

        if (!MoneyText.TryParse(form["amount"], out var amountCents))
        {
            return Back("/transfers/third-party", "amount");
        }

        var token = await AccessTokenAsync(http);
        if (token is null)
        {
            return Back("/transfers/third-party", "session");
        }

        var accounts = await bank.ListAccountsAsync(token, cancellationToken);
        if (accounts.Status == 0)
        {
            return Back("/transfers/third-party", "bank");
        }

        if (accounts.Body is null)
        {
            return Back("/transfers/third-party", "session");
        }

        var source = accounts.Body.FirstOrDefault(account => account.Id == sourceId);
        if (source is null)
        {
            return Back("/transfers/third-party", "source");
        }

        var recipient = await bank.LookupRecipientAsync(token, destinationNumber, cancellationToken);
        if (recipient.Status == StatusCodes.Status429TooManyRequests)
        {
            return Back("/transfers/third-party", "lookups");
        }

        if (recipient.Status == 0)
        {
            return Back("/transfers/third-party", "bank");
        }

        if (recipient.Body is null || !BankText.IsAccountNumber(recipient.Body.AccountNumber))
        {
            return Back("/transfers/third-party", "destination");
        }

        // La clave se crea al mostrar la confirmación, no cuando el navegador envía (RF-28).
        var draft = new TransferDraft(
            Guid.NewGuid(),
            source.Id,
            recipient.Body.AccountNumber,
            amountCents,
            BankText.AccountLabel(source.Kind, source.Number),
            DestinationLabel: recipient.Body.AccountNumber,
            recipient.Body.MaskedHolder,
            OwnAccounts: false);
        if (!await TransferSession.SaveDraftAsync(http, draft))
        {
            return Back("/transfers/third-party", "session");
        }

        return Results.Redirect("/transfers/confirm");
    }

    private static async Task<IResult> Confirm(
        HttpContext http,
        BankApiClient bank,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var form = await http.Request.ReadFormAsync(cancellationToken);
        var draft = await TransferSession.ReadDraftAsync(http);
        if (draft is null || !Matches(draft, form))
        {
            return Results.Text(
                "No hay una transferencia para confirmar.",
                "text/plain",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var token = await AccessTokenAsync(http);
        if (token is null)
        {
            return Results.Text(
                "No hay una transferencia para confirmar.",
                "text/plain",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var logger = loggerFactory.CreateLogger("CryptoLab.Web.Transfers");
        if (form["resume"] == "1" && !await TransferSession.TryConsumeResumeAsync(http))
        {
            // resume=1 es el POST automático. Sin la marca del callback no se envía:
            // un GET a /transfers/continue, tras Revisar, no confirma la transferencia (RF-27).
            logger.LogInformation("Se ignoró el reintento automático: no había marca del callback.");
            return Results.Text(
                "No hay una transferencia para confirmar.",
                "text/plain",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var result = await bank.CreateTransferAsync(
            token,
            draft.IdempotencyKey,
            draft.SourceAccountId,
            draft.DestinationAccountNumber,
            draft.AmountCents,
            cancellationToken);

        if (result.IsStepUp)
        {
            // El reintento automático ya volvió y la API sigue pidiendo step-up.
            // Otro challenge aquí, con el script de la página, no terminaría (bucle).
            if (form["resume"] == "1")
            {
                logger.LogInformation("La reautenticación no alcanzó para la transferencia.");
                return await DoneAsync(http, new TransferReceipt(false, "No se pudo confirmar la identidad para esta transferencia."));
            }

            if (!StepUpBinding.TryReadChallengeId(result.Authenticate, out var stepUpId))
            {
                // Sin el id, prompt=login emitiría un token que no está ligado a esta
                // operación. No se pide la reautenticación (T18b).
                logger.LogInformation("El 401 de step-up no traía el id del desafío.");
                return await DoneAsync(http, new TransferReceipt(false, "No se pudo confirmar la identidad para esta transferencia."));
            }

            // prompt=login y max_age=0: el inicio de esta ventana no autoriza el monto (RS-14).
            // El id va en la petición de autorización para que el access token lo repita (T18b).
            logger.LogInformation("La transferencia quedó a la espera de reautenticación.");
            var properties = new AuthenticationProperties { RedirectUri = "/transfers/continue" };
            properties.Items[TransferSession.StepUpItem] = "1";
            properties.Items[TransferSession.StepUpIdItem] = StepUpBinding.Format(stepUpId);
            return Results.Challenge(properties, [OpenIdConnectDefaults.AuthenticationScheme]);
        }

        if (result.Status == StatusCodes.Status409Conflict)
        {
            // La otra petición, con la misma clave, todavía no terminó. No es otro movimiento (US-20 ❌3).
            logger.LogInformation("La transferencia ya estaba en curso.");
            return Results.Content(
                """
                <!DOCTYPE html>
                <html lang="es">
                <head><meta charset="utf-8"><title>Transferencia en curso</title></head>
                <body>
                <h1>La transferencia ya se está procesando.</h1>
                <p>Hay un solo movimiento.</p>
                <p><a href="/accounts">Volver a mis cuentas</a></p>
                </body>
                </html>
                """,
                "text/html",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (result.Status == StatusCodes.Status201Created && result.Body is not null)
        {
            logger.LogInformation("La transferencia fue aceptada.");
            var message = "La transferencia se hizo. El saldo quedó en " + MoneyText.Format(result.Body.SourceBalanceAfterCents) + ".";
            return await DoneAsync(http, new TransferReceipt(true, message));
        }

        if (result.Status == 0)
        {
            logger.LogInformation("La API no respondió a la transferencia.");
            return await DoneAsync(http, new TransferReceipt(false, "No se pudo consultar el banco."));
        }

        logger.LogInformation("La API rechazó la transferencia {StatusCode}.", result.Status);
        return await DoneAsync(
            http,
            new TransferReceipt(false, result.Title ?? "No se pudo hacer la transferencia."));
    }

    private static bool Matches(TransferDraft draft, IFormCollection form)
    {
        if (!Guid.TryParse(form["idempotencyKey"], out var key)
            || !Guid.TryParse(form["sourceAccountId"], out var source)
            || !long.TryParse(form["amountCents"], NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
        {
            return false;
        }

        var destination = form["destinationAccountNumber"].ToString();
        return draft.IdempotencyKey == key
            && draft.SourceAccountId == source
            && draft.DestinationAccountNumber == destination
            && draft.AmountCents == amount;
    }

    private static async Task<IResult> DoneAsync(HttpContext http, TransferReceipt receipt)
    {
        if (!await TransferSession.SaveReceiptAsync(http, receipt))
        {
            return Results.Text(
                "No hay una transferencia para confirmar.",
                "text/plain",
                statusCode: StatusCodes.Status400BadRequest);
        }

        return Results.Redirect("/transfers/done");
    }

    private static IResult Back(string path, string error) => Results.Redirect(path + "?error=" + error);

    private static async Task<string?> AccessTokenAsync(HttpContext http)
    {
        var auth = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return auth.Properties?.GetTokenValue("access_token");
    }
}
