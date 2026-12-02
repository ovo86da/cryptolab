// Usuarios precargados del laboratorio (RF-01, T12). El mismo sub en el servidor
// de identidad y en la API: los procesos no se consultan al arrancar.
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace CryptoLab.Common;

/// <summary>Persona del seed de desarrollo. El <see cref="Subject"/> es el <c>sub</c> del token.</summary>
/// <param name="Key">Clave corta: <c>ana</c>, <c>bruno</c>, <c>carla</c> o <c>dora</c>.</param>
/// <param name="Subject">Id estable del usuario. La API lo usa como dueño de las cuentas.</param>
/// <param name="Email">Correo ya confirmado, del dominio <c>cryptolab.test</c>.</param>
/// <param name="HolderName">Nombre que la API enmascara. No sale completo (RF-27).</param>
public sealed record LabPerson(string Key, string Subject, string Email, string HolderName);

/// <summary>Los cuatro usuarios de RF-01. Los saldos no están aquí: salen de la configuración.</summary>
public static class LabPeople
{
    /// <summary>Quien transfiere en la demostración de USD 2.000.</summary>
    public static readonly LabPerson Ana = new("ana", "lab-ana", "ana@cryptolab.test", "Ana Quispe");

    /// <summary>
    /// Quien recibe y es la víctima del ataque de cuenta ajena. El nombre da
    /// <c>Br*** T.</c>, el ejemplo de RF-27.
    /// </summary>
    public static readonly LabPerson Bruno = new("bruno", "lab-bruno", "bruno@cryptolab.test", "Bruno Torres");

    /// <summary>Se usa para el bloqueo y la carrera de concurrencia.</summary>
    public static readonly LabPerson Carla = new("carla", "lab-carla", "carla@cryptolab.test", "Carla Mendoza");

    /// <summary>Tiene contraseña y no tiene TOTP, para mostrar la activación con el QR (RF-12).</summary>
    public static readonly LabPerson Dora = new("dora", "lab-dora", "dora@cryptolab.test", "Dora Vargas");

    /// <summary>Los cuatro, en un orden estable.</summary>
    public static readonly IReadOnlyList<LabPerson> All = [Ana, Bruno, Carla, Dora];
}

/// <summary>Decide si este arranque carga el seed de RF-01.</summary>
/// <remarks>
/// Hacen falta las dos condiciones. <see cref="IHostEnvironment.IsDevelopment"/> cumple
/// US-21 ❌6: un entorno de producción no crea estos usuarios aunque alguien copie la
/// clave. La clave solo está en <c>appsettings.Development.json</c>, que cargan
/// <c>dotnet run</c> y <c>up</c>. Las pruebas también arrancan en Development y crean
/// a <c>ana</c> ellas mismas; sin la clave, el seed no se adelanta.
/// </remarks>
public static class LabSeed
{
    /// <summary>Clave <c>CryptoLab:LoadDevelopmentSeed</c>.</summary>
    public const string ConfigurationKey = "LoadDevelopmentSeed";

    /// <summary><c>true</c> solo en Development y solo si la configuración lo pide.</summary>
    public static bool IsEnabled(IHostEnvironment environment, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(configuration);

        return environment.IsDevelopment()
            && configuration.GetValue<bool>($"{CryptoLabOptions.SectionName}:{ConfigurationKey}");
    }
}
