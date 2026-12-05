// Endpoints de la cuenta que no son páginas: cierre de sesión y opciones de passkey
// (RF-08, RF-10, RF-21). Todos validan el token antiforgery (RS-53, S04). Los de la plantilla para proveedores externos y para exportar
// los datos personales se quitaron en S01: ningún requisito los pide, y el export
// devolvía la semilla TOTP (H-01, H-06, RS-08).
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using CryptoLab.Identity;
using CryptoLab.Identity.Data;

namespace Microsoft.AspNetCore.Routing;

internal static class IdentityComponentsEndpointRouteBuilderExtensions
{
    /// <summary>Publica los endpoints que usan las páginas de <c>Components/Account/Pages</c>.</summary>
    public static IEndpointConventionBuilder MapAdditionalIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var accountGroup = endpoints.MapGroup("/Account");

        accountGroup.MapPost("/Logout", async (
            HttpContext context,
            [FromServices] SignInManager<ApplicationUser> signInManager,
            [FromServices] SecurityAudit audit,
            [FromServices] IAntiforgery antiforgery) =>
        {
            // Sin el token antiforgery, una página de otro puerto de localhost (same-site,
            // RS-43) cerraría la sesión de ana (RS-53, US-05 ❌12). Se valida aquí y no con
            // [FromForm]: ese binding lanza la excepción de antiforgery y el manejador de
            // errores genérico (RS-56) la convertía en un 500 en vez de un 400.
            if (!await antiforgery.IsRequestValidAsync(context))
            {
                return Results.BadRequest();
            }

            var returnUrl = context.Request.Form["returnUrl"].ToString();
            // La causa tiene que estar puesta antes de SignOut: el evento de la cookie
            // es el que escribe la fila (RS-38).
            audit.NoteSignOutCause(SecurityAudit.CauseUser);
            await signInManager.SignOutAsync();
            return Results.LocalRedirect($"~/{returnUrl}");
        });

        accountGroup.MapPost("/PasskeyCreationOptions", async (
            HttpContext context,
            [FromServices] UserManager<ApplicationUser> userManager,
            [FromServices] SignInManager<ApplicationUser> signInManager,
            [FromServices] IAntiforgery antiforgery) =>
        {
            await antiforgery.ValidateRequestAsync(context);

            var user = await userManager.GetUserAsync(context.User);
            if (user is null)
            {
                return Results.NotFound($"Unable to load user with ID '{userManager.GetUserId(context.User)}'.");
            }

            // Sin una reautenticación vigente de esta sesión para agregar una passkey no hay
            // challenge de alta. fetch() no sigue un redirect de página: 403, y el alta de
            // verdad también lo comprueba (US-03 ❌5, US-05 ❌10 y ❌11).
            var grants = context.RequestServices.GetRequiredService<ReauthenticationGrantStore>();
            if (!await grants.HasFreshAsync(user, context.User, SecurityAudit.ActionAddPasskey))
            {
                return Results.Content("Hace falta reautenticarse.", statusCode: StatusCodes.Status403Forbidden);
            }

            var userId = await userManager.GetUserIdAsync(user);
            var userName = await userManager.GetUserNameAsync(user) ?? "User";
            var optionsJson = await signInManager.MakePasskeyCreationOptionsAsync(new()
            {
                Id = userId,
                Name = userName,
                DisplayName = userName
            });
            return TypedResults.Content(optionsJson, contentType: "application/json");
        });

        accountGroup.MapPost("/PasskeyRequestOptions", async (
            HttpContext context,
            [FromServices] UserManager<ApplicationUser> userManager,
            [FromServices] SignInManager<ApplicationUser> signInManager,
            [FromServices] IAntiforgery antiforgery,
            [FromQuery] string? username) =>
        {
            await antiforgery.ValidateRequestAsync(context);

            var user = string.IsNullOrEmpty(username) ? null : await userManager.FindByNameAsync(username);
            var optionsJson = await signInManager.MakePasskeyRequestOptionsAsync(user);
            return TypedResults.Content(optionsJson, contentType: "application/json");
        });

        return accountGroup;
    }
}
