// Rutas publicadas del servidor de identidad y de la web (S04, RS-63, US-21 ❌8). La lista
// de cada componente es igual a una lista esperada: una página o un endpoint que llegue de
// una plantilla, o que alguien agregue sin requisito, hace fallar la prueba.
using CryptoLab.Tests.Identity;
using CryptoLab.Tests.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticAssets;
using Microsoft.Extensions.DependencyInjection;

namespace CryptoLab.Tests.Hosting;

public class PublishedRoutesTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 15, 0, 0, TimeSpan.Zero);

    // Endpoints comunes de Blazor: la redirección de los formularios SSR y el hub de
    // componentes interactivos. Ningún componente usa hoy un modo interactivo; el hub queda
    // anotado para la revisión de S04 (RS-53, RS-63).
    private static readonly string[] BlazorFramework =
    [
        "GET /_framework/opaque-redirect",
        "* /_blazor",
        "* /_blazor/disconnect/",
        "* /_blazor/initializers/",
        "* /_blazor/negotiate",
        // MapStaticAssets en Development (donde corre la demostración) sirve aquí los archivos
        // de wwwroot que no están en el manifiesto. No ejecuta código de la app.
        "GET,HEAD {**path:file}",
    ];

    [Fact]
    public async Task Identity_PublishedRoutes_AreExactlyTheExpectedOnes()
    {
        // US-21 ❌8, RS-63: quien recorre el servidor de identidad buscando páginas de la
        // plantilla (como /auth, que mostraba el usuario de la sesión) no encuentra ninguna
        // que no pida un requisito. Cada ruta lleva para qué está.
        var expected = new[]
        {
            "GET,POST /connect/authorize",                       // OIDC con la web (ADR 0002)
            "POST /connect/token",                               // OIDC con la web (ADR 0002)
            "GET,POST /connect/endsession",                      // cierre de sesión OIDC
            "GET,POST /",                                        // portada del servidor de identidad (T18c)
            "GET,POST /Error",                                   // RS-56
            "GET,POST /not-found",                               // RS-56
            "GET,POST /Account/AccessDenied",                    // destino de un acceso sin permiso
            "GET,POST /Account/ActivateTotp",                    // RF-12, US-24
            "GET,POST /Account/ConfirmEmail",                    // confirmación del correo (T21)
            "GET,POST /Account/InvalidUser",                     // sesión de un usuario que ya no existe
            "GET,POST /Account/Lockout",                         // RS-04
            "GET,POST /Account/Login",                           // inicio con passkey o contraseña
            "GET,POST /Account/LoginWith2fa",                    // TOTP del inicio
            "GET,POST /Account/LoginWithRecoveryCode",           // inicio con un código (T22)
            "GET,POST /Account/Register",                        // registro (T21); su contraseña cumple RS-01
            "GET,POST /Account/RegisterConfirmation",            // aviso de confirmar el correo (T21)
            "GET,POST /Account/Manage",                          // gestión de la cuenta
            "GET,POST /Account/Manage/ChangePassword",           // RF-17
            "GET,POST /Account/Manage/CloseOtherSessions",       // RF-22
            "GET,POST /Account/Manage/DeletePasskey/{Id}",       // eliminar una passkey (T09)
            "GET,POST /Account/Manage/GenerateRecoveryCodes",    // RF-14
            "GET,POST /Account/Manage/Passkeys",                 // agregar y listar passkeys (T08)
            "GET,POST /Account/Manage/Reauthenticate",           // RF-20
            "GET,POST /Account/Manage/RenamePasskey/{Id}",       // nombre de la passkey (RS-16)
            "GET,POST /Account/Manage/TwoFactorAuthentication",  // RF-14
            "POST /Account/Logout",                              // cierre de sesión (RS-53)
            "POST /Account/PasskeyCreationOptions",              // challenge de alta de passkey (T08)
            "POST /Account/PasskeyRequestOptions",               // challenge del inicio con passkey (T08)
        };
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);

        AssertRoutes(expected, host.App);
    }

    [Fact]
    public async Task Web_PublishedRoutes_AreExactlyTheExpectedOnes()
    {
        // US-21 ❌8, RS-63: lo mismo en la web. Cada ruta lleva para qué está.
        var expected = new[]
        {
            "GET,POST /",                                        // portada de la web
            "GET,POST /Error",                                   // RS-56
            "GET,POST /not-found",                               // RS-56
            "GET /login",                                        // inicia el flujo OIDC (ADR 0002)
            "GET /register",                                     // lleva al registro del servidor de identidad (T21)
            "POST /logout",                                      // cierre de sesión (RS-53)
            "GET,POST /logout/confirm",                          // confirmación del cierre de sesión
            "GET,POST /signin-rejected",                         // reautenticación de otro usuario (RS-14)
            "GET,POST /accounts",                                // cuentas
            "GET,POST /accounts/{AccountId:guid}",               // detalle de una cuenta
            "GET,POST /movements",                               // movimientos
            "GET,POST /security",                                // seguridad de la cuenta
            "GET /security/passkeys",                            // lleva a las passkeys del servidor de identidad
            "GET /security/password",                            // lleva a cambiar la contraseña (RF-17)
            "GET /security/recovery-codes",                      // lleva a regenerar los códigos (RF-14)
            "GET /security/sessions",                            // lleva a "cerrar las demás" (RF-22)
            "GET,POST /transfers/new",                           // elegir el tipo de transferencia
            "GET,POST /transfers/own",                           // transferencia entre cuentas propias
            "GET,POST /transfers/third-party",                   // transferencia a un tercero
            "POST /transfers/own/preview",                       // vista previa, cuentas propias
            "POST /transfers/third-party/preview",               // vista previa, tercero
            "GET,POST /transfers/confirm",                       // confirmar la transferencia
            "GET,POST /transfers/continue",                      // vuelta de la reautenticación (RF-29)
            "POST /transfers",                                   // ejecutar la transferencia
            "GET,POST /transfers/done",                          // resultado
        };
        var clock = new MutableTimeProvider(Start);
        await using var authority = await FakeAuthority.StartAsync();
        await using var web = await WebLab.StartAsync(clock, authority);

        AssertRoutes(expected, web.App);
    }

    private static void AssertRoutes(IEnumerable<string> expected, WebApplication app)
    {
        var published = app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            // Los archivos de wwwroot no son páginas ni endpoints con lógica.
            .Where(endpoint => endpoint.Metadata.GetMetadata<StaticAssetDescriptor>() is null)
            .Select(endpoint => Describe(endpoint))
            // Los que agregan las propias pruebas para preparar el estado.
            .Where(route => !route.Contains(" /tests/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            expected.Concat(BlazorFramework).Order(StringComparer.Ordinal),
            published);
    }

    private static string Describe(RouteEndpoint endpoint)
    {
        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
        var verb = methods is { Count: > 0 } ? string.Join(",", methods) : "*";
        var raw = endpoint.RoutePattern.RawText ?? "";
        return $"{verb} {(raw.StartsWith('/') || raw.StartsWith('{') ? raw : "/" + raw)}";
    }
}
