// Operación pendiente de la BFF: vive en el ticket de la sesión, no en el navegador (T18, RF-28).
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace CryptoLab.Web;

/// <summary>
/// Transferencia ya revisada, a la espera de confirmar o de volver del step-up.
/// La clave nace aquí, cuando se guarda el resumen (RF-28).
/// </summary>
/// <param name="IdempotencyKey">UUID de esta confirmación. El navegador solo la devuelve.</param>
/// <param name="SourceAccountId">Cuenta de origen, ya comprobada contra la lista del usuario.</param>
/// <param name="DestinationAccountNumber">Diez dígitos del destino.</param>
/// <param name="AmountCents">Centavos ya leídos del texto.</param>
/// <param name="SourceLabel">Texto del origen en el resumen.</param>
/// <param name="DestinationLabel">Texto del destino cuando es una cuenta propia.</param>
/// <param name="MaskedHolder">Titular enmascarado, solo en una transferencia a un tercero.</param>
/// <param name="OwnAccounts"><c>true</c> si el destino también es del usuario (RF-26).</param>
public sealed record TransferDraft(
    Guid IdempotencyKey,
    Guid SourceAccountId,
    string DestinationAccountNumber,
    long AmountCents,
    string SourceLabel,
    string DestinationLabel,
    string? MaskedHolder,
    bool OwnAccounts);

/// <summary>Resultado que ve la persona después del POST. No va en la query: el mensaje no se elige desde la URL.</summary>
/// <param name="Succeeded"><c>true</c> si la API aceptó la transferencia.</param>
/// <param name="Message">Texto ya acotado, en español.</param>
public sealed record TransferReceipt(bool Succeeded, string Message);

/// <summary>Lee y escribe la operación pendiente en el ticket de la cookie de sesión.</summary>
public static class TransferSession
{
    /// <summary>Entrada del ticket con el <see cref="TransferDraft"/>.</summary>
    public const string PendingItem = "cryptolab.pending_transfer";

    /// <summary>Entrada del ticket con el <see cref="TransferReceipt"/>.</summary>
    public const string ReceiptItem = "cryptolab.transfer_receipt";

    /// <summary>
    /// Marca de <c>AuthenticationProperties</c> para el challenge de step-up.
    /// <see cref="WebSession.OnRedirectToIdentityProvider"/> la convierte en
    /// <c>prompt=login</c> y <c>max_age=0</c>.
    /// </summary>
    public const string StepUpItem = "cryptolab.step_up";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Guarda el borrador en el ticket actual. El cierre de sesión lo borra con el ticket.</summary>
    public static Task<bool> SaveDraftAsync(HttpContext http, TransferDraft draft) =>
        SaveAsync(http, PendingItem, JsonSerializer.Serialize(draft, Json));

    /// <summary>Guarda el resultado y deja el borrador: un segundo clic manda la misma clave (US-20 ❌3).</summary>
    public static Task<bool> SaveReceiptAsync(HttpContext http, TransferReceipt receipt) =>
        SaveAsync(http, ReceiptItem, JsonSerializer.Serialize(receipt, Json));

    /// <summary>Borrador de esta sesión, o null si no hay confirmación pendiente.</summary>
    public static async Task<TransferDraft?> ReadDraftAsync(HttpContext http)
    {
        var json = await ReadAsync(http, PendingItem);
        return json is null ? null : JsonSerializer.Deserialize<TransferDraft>(json, Json);
    }

    /// <summary>Último resultado guardado, para la página que sigue al POST.</summary>
    public static async Task<TransferReceipt?> ReadReceiptAsync(HttpContext http)
    {
        var json = await ReadAsync(http, ReceiptItem);
        return json is null ? null : JsonSerializer.Deserialize<TransferReceipt>(json, Json);
    }

    /// <summary>
    /// El step-up firma un ticket nuevo. Sin esta copia, la clave generada al mostrar
    /// la confirmación se perdería y la repetición sería otra operación (RF-28).
    /// </summary>
    public static void CopyPending(AuthenticateResult current, TokenValidatedContext context)
    {
        if (context.Properties is null
            || current.Properties?.Items.TryGetValue(PendingItem, out var json) != true
            || string.IsNullOrEmpty(json))
        {
            return;
        }

        context.Properties.Items[PendingItem] = json;
    }

    private static async Task<bool> SaveAsync(HttpContext http, string item, string json)
    {
        var auth = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (auth.Principal is null || auth.Properties is null)
        {
            return false;
        }

        auth.Properties.Items[item] = json;
        await http.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            auth.Principal,
            auth.Properties);
        return true;
    }

    private static async Task<string?> ReadAsync(HttpContext http, string item)
    {
        var auth = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return auth.Properties?.Items.TryGetValue(item, out var json) == true && !string.IsNullOrEmpty(json)
            ? json
            : null;
    }
}
