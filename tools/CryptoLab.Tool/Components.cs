// Herramienta local (T02): los componentes que levanta "up", cada uno en su puerto fijo
// (oidc-client-registration.md §1), y la configuración que reciben.
namespace CryptoLab.Tool;

/// <summary>Un proyecto que <c>up</c> ejecuta con <c>dotnet run</c>.</summary>
/// <param name="Name">Nombre corto para el prefijo de la salida.</param>
/// <param name="ProjectDirectory">Carpeta del proyecto (ruta absoluta).</param>
/// <param name="Environment">Variables de entorno adicionales.</param>
public sealed record Component(string Name, string ProjectDirectory, IReadOnlyDictionary<string, string> Environment);

/// <summary>
/// Los cuatro componentes de la demostración.
/// </summary>
public static class Components
{
    /// <summary>
    /// Perfil de <c>launchSettings.json</c> de cada proyecto: fija los puertos 7101, 7102,
    /// 7103 y 7199/7198 en <c>localhost</c> y el entorno Development.
    /// </summary>
    public const string LaunchProfile = "https";

    /// <summary>Base SQLite del servidor de identidad, dentro de <c>data/</c>.</summary>
    public const string IdentityDatabaseFileName = "identity.db";

    /// <summary>Base SQLite de la API, dentro de <c>data/</c>. <c>reset</c> borra <c>*.db</c>.</summary>
    public const string ApiDatabaseFileName = "api.db";

    /// <summary>
    /// Lista de componentes con la configuración que les pasa la herramienta.
    /// </summary>
    /// <remarks>
    /// La cadena de conexión va con ruta absoluta porque SQLite resuelve una ruta relativa
    /// contra la carpeta actual, y así <c>reset</c> y el componente apuntan siempre al mismo
    /// archivo de <c>data/</c>. La carpeta de claves se pasa solo si el operador la cambió.
    /// </remarks>
    public static IReadOnlyList<Component> All(RepositoryLayout layout, string? keysPath)
    {
        var common = new Dictionary<string, string>();
        if (keysPath is not null)
        {
            common["CryptoLab__KeysPath"] = keysPath;
        }

        var identity = new Dictionary<string, string>(common)
        {
            ["ConnectionStrings__DefaultConnection"] =
                $"DataSource={Path.Combine(layout.DataPath, IdentityDatabaseFileName)};Cache=Shared",
        };
        var api = new Dictionary<string, string>(common)
        {
            ["ConnectionStrings__DefaultConnection"] =
                $"DataSource={Path.Combine(layout.DataPath, ApiDatabaseFileName)};Cache=Shared",
        };

        return
        [
            new("identity", Path.Combine(layout.Root, "src", "CryptoLab.Identity"), identity),
            new("web", Path.Combine(layout.Root, "src", "CryptoLab.Web"), common),
            new("api", Path.Combine(layout.Root, "src", "CryptoLab.Api"), api),
            new("attack", Path.Combine(layout.Root, "tools", "CryptoLab.AttackPage"), common),
        ];
    }
}
