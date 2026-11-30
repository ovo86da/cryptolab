// Herramienta local (T02): "keys init" crea los archivos de claves del laboratorio
// fuera del repositorio (RS-35) y el secreto del cliente OIDC de la web (RS-58).
using System.Buffers.Text;
using System.Security.Cryptography;

namespace CryptoLab.Tool;

/// <summary>Resultado de <see cref="KeyFiles.Init"/>.</summary>
/// <param name="Created">Archivos creados, con su ruta completa.</param>
/// <param name="AlreadyExisting">Archivos que ya existían; si hay alguno, no se creó nada.</param>
public sealed record KeysInitResult(IReadOnlyList<string> Created, IReadOnlyList<string> AlreadyExisting)
{
    /// <summary><c>true</c> si se crearon los tres archivos.</summary>
    public bool Succeeded => AlreadyExisting.Count == 0;
}

/// <summary>
/// Crea <c>master.key</c>, <c>pepper.key</c> y <c>web-client.secret</c> en la carpeta de claves.
/// </summary>
/// <remarks>
/// Es solo para mostrar el patrón: el archivo queda en la misma máquina que la base de
/// datos; en producción la clave iría en un KMS o un HSM (RS-35). Las aplicaciones nunca
/// generan una clave: si falta, no arrancan (RS-35, T03). Por eso la única forma de crear
/// una es este comando, y se niega a sobrescribir.
/// </remarks>
public static class KeyFiles
{
    /// <summary>Clave maestra que cifra la clave de datos de las semillas TOTP (RS-35).</summary>
    public const string MasterKeyFileName = "master.key";

    /// <summary>Pepper del hash de contraseñas (RS-35).</summary>
    public const string PepperKeyFileName = "pepper.key";

    /// <summary>Secreto del cliente confidencial <c>cryptolab-web</c> (RS-58).</summary>
    public const string WebClientSecretFileName = "web-client.secret";

    /// <summary>Los tres archivos que crea <c>keys init</c>.</summary>
    public static readonly IReadOnlyList<string> FileNames =
        [MasterKeyFileName, PepperKeyFileName, WebClientSecretFileName];

    /// <summary>
    /// Tamaño de cada clave: 32 bytes (256 bits). Para el secreto del cliente lo fija
    /// <c>oidc-client-registration.md</c> §3; para las claves es el tamaño de AES-256.
    /// </summary>
    public const int KeySizeBytes = 32;

    /// <summary>
    /// Solo el dueño lee y escribe (<c>600</c>), como exige RS-35 en macOS y Linux. En
    /// Windows no aplica: el archivo hereda la ACL de la carpeta del usuario (limitación
    /// documentada de RS-35).
    /// </summary>
    public const UnixFileMode KeyFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>La carpeta también es solo del dueño (<c>700</c>), para no revelar ni dejar reemplazar los archivos.</summary>
    public const UnixFileMode KeyDirectoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Carpeta de claves por defecto: <c>~/.cryptolab/keys</c>, fuera del repositorio (RS-35).</summary>
    public static string DefaultKeysPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cryptolab", "keys");

    /// <summary>
    /// Crea los tres archivos con 32 bytes aleatorios en base64url, o ninguno si ya existe alguno.
    /// </summary>
    /// <remarks>
    /// Si ya existe uno, no se crea ninguno: sobrescribir un <c>.key</c> dejaría ilegibles
    /// todas las semillas y los hashes (US-22 ❌12), y crear solo los que faltan generaría en
    /// silencio una clave nueva junto a una base cifrada con la anterior, que es justo lo que
    /// RS-35 prohíbe.
    /// </remarks>
    public static KeysInitResult Init(string keysPath)
    {
        var paths = FileNames.Select(name => Path.Combine(keysPath, name)).ToList();
        var existing = paths.Where(File.Exists).ToList();
        if (existing.Count > 0)
        {
            return new KeysInitResult([], existing);
        }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(keysPath);
        }
        else
        {
            Directory.CreateDirectory(keysPath, KeyDirectoryMode);
        }

        var created = new List<string>();
        foreach (var path in paths)
        {
            WriteNewKeyFile(path);
            created.Add(path);
        }

        return new KeysInitResult(created, []);
    }

    private static void WriteNewKeyFile(string path)
    {
        // FileMode.CreateNew falla si el archivo apareció entre la comprobación y la
        // escritura, así que nunca sobrescribe. UnixCreateMode crea el archivo ya con 600:
        // no hay un instante en que otro usuario pueda leerlo (como pasaría con crear y
        // después llamar a File.SetUnixFileMode).
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = KeyFileMode;
        }

        var key = RandomNumberGenerator.GetBytes(KeySizeBytes);
        try
        {
            using var stream = new FileStream(path, options);
            using var writer = new StreamWriter(stream);
            writer.Write(Base64Url.EncodeToString(key));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        if (!OperatingSystem.IsWindows())
        {
            // El umask solo puede quitar permisos, nunca agregarlos; se fija de nuevo para
            // que el resultado sea exactamente 600, que es lo que comprueba T03 al arrancar.
            File.SetUnixFileMode(path, KeyFileMode);
        }
    }
}
