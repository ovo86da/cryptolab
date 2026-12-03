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

    /// <summary>
    /// Id del desafío, en las propiedades del challenge. Pasa a <c>step_up_id</c> de
    /// <c>/connect/authorize</c> y no se queda en el ticket (T18b).
    /// </summary>
    public const string StepUpIdItem = "cryptolab.step_up_id";

    /// <summary>
    /// Marca de un solo uso, en el ticket, para el POST automático de <c>/transfers/continue</c>.
    /// La pone el callback de step-up y se consume al enviar.
    /// </summary>
    /// <remarks>
    /// Sin ella esa URL no envía el borrador. Una navegación de primer nivel desde otro
    /// origen lleva la cookie (<c>SameSite=Lax</c>, RFC 6265bis) y, si la página enviara
    /// sola, se saltaría el resumen del titular (RF-27) y el POST cruzado que ya rechaza
    /// US-18 ❌11.
    /// </remarks>
    public const string ResumeItem = "cryptolab.resume_once";

    /// <summary>Aviso, en esta petición, de que el reintento ya se consumió. Otro <c>SignIn</c> no debe reponer la marca.</summary>
    private const string ResumeConsumedKey = "CryptoLab.Web.ResumeConsumed";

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

    /// <summary>
    /// Arma el reintento automático. Solo si este callback es el del step-up: la marca
    /// del challenge no autoriza por sí sola un envío.
    /// </summary>
    public static void ArmResume(TokenValidatedContext context)
    {
        if (context.Properties is null
            || !context.Properties.Items.TryGetValue(StepUpItem, out var stepUp)
            || stepUp != "1")
        {
            return;
        }

        // No se deja el flag del challenge ni el id en la sesión. El permiso de enviar
        // es la marca de un solo uso, y se quita al mandar la petición (RF-27). El id
        // ya viajó al access token; guardarlo aquí no demuestra la reautenticación (RS-14).
        context.Properties.Items.Remove(StepUpItem);
        context.Properties.Items.Remove(StepUpIdItem);
        context.Properties.Items[ResumeItem] = "1";
    }

    /// <summary>Hay un reintento automático pendiente, todavía no enviado.</summary>
    public static async Task<bool> HasResumeAsync(HttpContext http)
    {
        var value = await ReadAsync(http, ResumeItem);
        return value == "1";
    }

    /// <summary>
    /// Consume la marca. <c>true</c> solo si estaba: el reintento se gasta al enviarlo
    /// y un segundo POST con <c>resume=1</c> ya no sale hacia la API.
    /// </summary>
    public static async Task<bool> TryConsumeResumeAsync(HttpContext http)
    {
        var auth = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (auth.Principal is null || auth.Properties is null)
        {
            return false;
        }

        if (!auth.Properties.Items.TryGetValue(ResumeItem, out var value) || value != "1")
        {
            return false;
        }

        auth.Properties.Items.Remove(ResumeItem);
        http.Items[ResumeConsumedKey] = true;
        await http.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            auth.Principal,
            auth.Properties);
        return true;
    }

    private static async Task<bool> SaveAsync(HttpContext http, string item, string json)
    {
        var auth = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (auth.Principal is null || auth.Properties is null)
        {
            return false;
        }

        // El SignIn del recibo lee el ticket de la petición, que todavía tenía la marca.
        // Si esta petición ya la consumió, no se vuelve a guardar (un solo envío).
        if (http.Items.ContainsKey(ResumeConsumedKey))
        {
            auth.Properties.Items.Remove(ResumeItem);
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
