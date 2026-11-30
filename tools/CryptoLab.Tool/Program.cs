// Herramienta local de CryptoLab (T02): crea las claves fuera del repositorio
// (keys init), levanta el laboratorio (up) y vuelve al estado inicial (reset).
// En C# para que el mismo comando funcione en macOS, Windows y Linux (RNF-10).
using CryptoLab.Tool;

const string Usage = """
    Uso: dotnet run --project tools/CryptoLab.Tool -- <comando> [--keys-path <carpeta>]

    Comandos:
      keys init   Crea master.key, pepper.key y web-client.secret. No sobrescribe.
      up          Levanta Mailpit y los componentes. Ctrl+C detiene todo.
      reset       Borra las bases de data/ (estado inicial). No toca las claves.

    La carpeta de claves es, por orden: --keys-path, la variable CryptoLab__KeysPath
    o ~/.cryptolab/keys.
    """;

var arguments = args.ToList();
string? keysPathOverride = null;
var keysPathIndex = arguments.IndexOf("--keys-path");
if (keysPathIndex >= 0)
{
    if (keysPathIndex + 1 >= arguments.Count)
    {
        Console.Error.WriteLine(Usage);
        return 2;
    }

    keysPathOverride = Path.GetFullPath(arguments[keysPathIndex + 1]);
    arguments.RemoveRange(keysPathIndex, 2);
}

keysPathOverride ??= Environment.GetEnvironmentVariable("CryptoLab__KeysPath") is { Length: > 0 } fromEnv
    ? Path.GetFullPath(fromEnv)
    : null;
var keysPath = keysPathOverride ?? KeyFiles.DefaultKeysPath();

switch (arguments)
{
    case ["keys", "init"]:
        {
            var result = KeyFiles.Init(keysPath);
            if (!result.Succeeded)
            {
                // Sin sobrescribir: perder un .key deja ilegibles las semillas y los hashes (RS-35).
                Console.Error.WriteLine("Ya existen estos archivos; no se cambió ni se creó ninguno:");
                result.AlreadyExisting.ToList().ForEach(path => Console.Error.WriteLine($"  {path}"));
                return 1;
            }

            Console.WriteLine("Claves creadas (solo para el laboratorio; en producción irían en un KMS o un HSM):");
            result.Created.ToList().ForEach(path => Console.WriteLine($"  {path}"));
            return 0;
        }

    case ["up"]:
    case ["reset"]:
        {
            var layout = RepositoryLayout.Find(Directory.GetCurrentDirectory());
            if (layout is null)
            {
                Console.Error.WriteLine("Ejecuta el comando dentro del repositorio de CryptoLab.");
                return 1;
            }

            if (arguments[0] == "up")
            {
                return await UpCommand.RunAsync(layout, keysPath, keysPathOverride);
            }

            try
            {
                var deleted = DataReset.DeleteDatabases(layout.DataPath);
                Console.WriteLine(deleted.Count == 0
                    ? $"No había bases en {layout.DataPath}."
                    : $"Bases borradas: {string.Join(", ", deleted.Select(Path.GetFileName))}.");
                Console.WriteLine("Al arrancar en Development, cada componente vuelve a crear su base con el seed.");
                return 0;
            }
            catch (IOException)
            {
                // En Windows una base abierta no se puede borrar.
                Console.Error.WriteLine("No se pudo borrar una base. Detén \"up\" y vuelve a intentarlo.");
                return 1;
            }
        }

    default:
        Console.Error.WriteLine(Usage);
        return 2;
}
