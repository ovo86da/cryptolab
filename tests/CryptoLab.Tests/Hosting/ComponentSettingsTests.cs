// Cada host de prueba lee los appsettings de su componente (nota de T20).
using CryptoLab.Common;

namespace CryptoLab.Tests.Hosting;

public class ComponentSettingsTests
{
    [Fact]
    public void TestOutput_HasNoComponentAppSettings()
    {
        // Si volviera a copiarse uno, un host que olvide UseComponentSettings leería en
        // silencio el de otro componente: el último que copió MSBuild.
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "appsettings.json")));
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json")));
    }

    [Theory]
    [InlineData(CryptoLabComponent.Identity, "identity.db", "Warning")]
    [InlineData(CryptoLabComponent.Api, "api.db", null)]
    [InlineData(CryptoLabComponent.Web, null, null)]
    public void UseComponentSettings_ReadsTheComponentsOwnFiles(
        CryptoLabComponent component,
        string? database,
        string? openIddictLevel)
    {
        // La cadena de conexión y el nivel de OpenIddict solo están en el archivo de su
        // componente. Con el archivo de otro, la API abriría la base del servidor de identidad.
        var builder = WebApplication.CreateBuilder();
        builder.Environment.EnvironmentName = Environments.Development;
        builder.UseComponentSettings(component);
        var configuration = builder.Configuration;

        var connection = configuration.GetConnectionString("DefaultConnection");
        if (database is null)
        {
            Assert.Null(connection);
        }
        else
        {
            Assert.EndsWith(database + ";Cache=Shared", connection, StringComparison.Ordinal);
        }

        Assert.Equal(openIddictLevel, configuration["Logging:LogLevel:OpenIddict"]);
        Assert.Equal("Demo", configuration["CryptoLab:Profile"]);
    }

    [Fact]
    public void UseComponentSettings_LoadsTheEnvironmentFileOfTheBuilder()
    {
        // La demostración corre en Development: el seed solo se enciende con ese archivo.
        var builder = WebApplication.CreateBuilder();
        builder.Environment.EnvironmentName = Environments.Development;
        builder.UseComponentSettings(CryptoLabComponent.Api);
        var configuration = builder.Configuration;

        Assert.Equal("True", configuration[$"CryptoLab:{LabSeed.ConfigurationKey}"], ignoreCase: true);
    }
}
