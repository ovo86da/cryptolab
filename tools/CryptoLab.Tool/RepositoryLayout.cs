// Herramienta local (T02): ubica la raíz del repositorio y las carpetas que usan
// up y reset, para que los comandos funcionen igual desde cualquier carpeta.
namespace CryptoLab.Tool;

/// <summary>
/// Rutas del repositorio que necesita la herramienta local.
/// </summary>
public sealed class RepositoryLayout
{
    private const string SolutionFileName = "CryptoLab.sln";

    private RepositoryLayout(string root)
    {
        Root = root;
    }

    /// <summary>Raíz del repositorio (la carpeta de <c>CryptoLab.sln</c>).</summary>
    public string Root { get; }

    /// <summary>
    /// Carpeta de las bases SQLite locales. Está en <c>.gitignore</c> (<c>/data/</c>) y es
    /// lo único que borra <c>reset</c> (RF-02).
    /// </summary>
    public string DataPath => Path.Combine(Root, "data");

    /// <summary>Ruta absoluta de la solución.</summary>
    public string SolutionPath => Path.Combine(Root, SolutionFileName);

    /// <summary>
    /// Busca la raíz subiendo desde <paramref name="startDirectory"/> hasta encontrar
    /// <c>CryptoLab.sln</c>.
    /// </summary>
    /// <returns>El layout, o <c>null</c> si la carpeta no está dentro del repositorio.</returns>
    public static RepositoryLayout? Find(string startDirectory)
    {
        for (var dir = new DirectoryInfo(startDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, SolutionFileName)))
            {
                return new RepositoryLayout(dir.FullName);
            }
        }

        return null;
    }
}
