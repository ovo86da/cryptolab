// Política de contraseñas de RS-01 (S04, H-21, US-08 ❌2): largo de 12 a 128 caracteres
// Unicode, sin reglas de composición y con la lista local de prohibidas. Se aplica al
// registro de la plantilla y a UserManager; el cambio de contraseña está en TemplatePagesTests.
using System.Net;
using CryptoLab.Common;
using CryptoLab.Identity;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CryptoLab.Tests.Identity;

public class PasswordPolicyTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 15, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("corta-de-11")]
    [InlineData("Password1234")]
    [InlineData("CONTRASEÑA123")]
    [InlineData("cryptolab2026")]
    public async Task Validate_WeakPassword_IsRejectedWithTheReason(string password)
    {
        // US-08 ❌2: un atacante que prueba contraseñas en línea empieza por las cortas y las
        // más usadas. Una de menos de 12 caracteres o de la lista local se rechaza, aunque
        // cambien las mayúsculas, y el error dice por qué.
        var (validator, manager) = await NewValidatorAsync();

        var result = await validator.ValidateAsync(manager, new ApplicationUser(), password);

        Assert.False(result.Succeeded);
        var error = Assert.Single(result.Errors);
        Assert.Contains(error.Code, new[] { "PasswordTooShort", "PasswordBanned" });
        Assert.False(string.IsNullOrWhiteSpace(error.Description));
    }

    [Fact]
    public async Task Validate_SixEmojis_IsTooShort()
    {
        // US-08 ❌2: seis emojis son 12 unidades UTF-16. Identity contaría 12 y la dejaría
        // pasar; RS-01 cuenta caracteres Unicode (NIST SP 800-63B-4): son 6.
        var (validator, manager) = await NewValidatorAsync();

        var result = await validator.ValidateAsync(manager, new ApplicationUser(), string.Concat(Enumerable.Repeat("😀", 6)));

        Assert.Equal("PasswordTooShort", Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Validate_LongerThanTheMaximum_IsRejected()
    {
        // RS-01: el máximo es 128. Una de 129 se rechaza con su motivo; así nadie manda a
        // PBKDF2 un texto enorme en cada intento.
        var (validator, manager) = await NewValidatorAsync();

        var result = await validator.ValidateAsync(manager, new ApplicationUser(), new string('x', 120) + "-largo-1");
        var tooLong = await validator.ValidateAsync(manager, new ApplicationUser(), new string('x', 129));

        Assert.True(result.Succeeded);
        Assert.Equal("PasswordTooLong", Assert.Single(tooLong.Errors).Code);
    }

    [Theory]
    [InlineData("frase sin numeros ni simbolos")]
    [InlineData("doce-letras")]
    [InlineData("ñandú-que-corre")]
    public async Task Validate_WithoutCompositionRules_AcceptsOrRejectsOnlyByLength(string password)
    {
        // RS-01: no hay reglas de composición. Una frase en minúsculas de 12 o más pasa;
        // "doce-letras" tiene 11 y no pasa, por el largo y no por faltarle una mayúscula.
        var (validator, manager) = await NewValidatorAsync();

        var result = await validator.ValidateAsync(manager, new ApplicationUser(), password);

        Assert.Equal(password.Length >= 12, result.Succeeded);
    }

    [Fact]
    public async Task UserManager_CreateWithShortPassword_IsRejected()
    {
        // US-08 ❌2, H-21: Identity traía 6 caracteres con composición. Con UserManager, que
        // usan el registro, el cambio y el seed, una contraseña de 11 no se guarda.
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);
        using var scope = host.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var created = await users.CreateAsync(
            new ApplicationUser { UserName = "eva@cryptolab.test", Email = "eva@cryptolab.test" },
            "corta-de-11");

        Assert.False(created.Succeeded);
        Assert.Null(await users.FindByEmailAsync("eva@cryptolab.test"));
    }

    [Theory]
    [InlineData("Abc-123!", "al menos 12 caracteres")]
    [InlineData("password1234", "de las más usadas")]
    public async Task Register_WeakPassword_IsRejectedWithTheReasonAndNoAccount(string password, string reason)
    {
        // US-08 ❌2, H-21: alguien abre una cuenta en la página de registro de la plantilla
        // con una contraseña corta o de la lista. No se crea la cuenta y la página dice por qué.
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        var page = new Uri(host.BaseUri, "/Account/Register");
        var token = await client.AntiforgeryTokenAsync(page);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "register",
            ["__RequestVerificationToken"] = token,
            ["Input.Email"] = "eva@cryptolab.test",
            ["Input.Password"] = password,
            ["Input.ConfirmPassword"] = password,
        });

        var response = await client.PostAsync(page, body);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(reason, html, StringComparison.Ordinal);
        using var scope = host.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Null(await users.FindByEmailAsync("eva@cryptolab.test"));
    }

    [Fact]
    public void BannedList_IsLoadedFromTheAssembly()
    {
        // RS-01: la lista es local, viene dentro del ensamblado y no está vacía. Si faltara,
        // el constructor fallaría en vez de aceptar todo.
        var list = new BannedPasswordList();

        Assert.True(list.Count > 50, $"La lista tiene {list.Count} entradas.");
        Assert.True(list.Contains("PASSWORD1234"));
        Assert.False(list.Contains("Contraseña-de-prueba-1"));
    }

    private static Task<(PasswordPolicyValidator Validator, UserManager<ApplicationUser> Manager)> NewValidatorAsync()
    {
        // El validador no usa el manager: los mensajes salen del describer que recibe.
        var options = Options.Create(new CryptoLabOptions
        {
            PasswordMinLength = CryptoLabOptions.DesignPasswordMinLength,
            PasswordMaxLength = CryptoLabOptions.DesignPasswordMaxLength,
        });
        var validator = new PasswordPolicyValidator(new BannedPasswordList(), options, new SpanishIdentityErrorDescriber());
        return Task.FromResult((validator, (UserManager<ApplicationUser>)null!));
    }
}
