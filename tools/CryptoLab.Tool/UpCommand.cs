// Herramienta local (T02): "up" levanta Mailpit en Docker y los cuatro componentes en sus
// puertos fijos, con un solo comando que funciona en macOS, Windows y Linux (RNF-10).
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CryptoLab.Tool;

/// <summary>
/// Levanta el laboratorio y lo detiene con Ctrl+C.
/// </summary>
public static class UpCommand
{
    /// <summary>
    /// Ejecuta <c>up</c>.
    /// </summary>
    /// <returns>El código de salida del proceso.</returns>
    public static async Task<int> RunAsync(RepositoryLayout layout, string keysPath, string? keysPathOverride)
    {
        // Sin claves los componentes no arrancan (RS-35, T03); se avisa aquí, antes de
        // levantar nada, con el comando que las crea. Nunca se generan desde up.
        var missing = KeyFiles.FileNames.Where(name => !File.Exists(Path.Combine(keysPath, name))).ToList();
        if (missing.Count > 0)
        {
            Console.Error.WriteLine($"Faltan archivos en {keysPath}: {string.Join(", ", missing)}.");
            Console.Error.WriteLine("Créalos con: dotnet run --project tools/CryptoLab.Tool -- keys init");
            return 1;
        }

        Directory.CreateDirectory(layout.DataPath);

        // Un contenedor anterior con el mismo nombre impediría arrancar; se descarta junto
        // con sus correos, que son solo de la demostración.
        await RunToCompletionAsync("docker", Mailpit.RemoveArguments(), layout.Root, quiet: true);
        if (await RunToCompletionAsync("docker", Mailpit.RunArguments(), layout.Root) != 0)
        {
            Console.Error.WriteLine("No se pudo arrancar Mailpit. ¿Está Docker en ejecución?");
            return 1;
        }

        Console.WriteLine($"Mailpit: SMTP 127.0.0.1:{Mailpit.SmtpPort}, interfaz http://127.0.0.1:{Mailpit.HttpPort}");

        // Se compila una vez antes de arrancar: cuatro "dotnet run" que compilan en paralelo
        // se pisan en las carpetas obj/ de CryptoLab.Common.
        if (await RunToCompletionAsync("dotnet", ["build", layout.SolutionPath], layout.Root) != 0)
        {
            Console.Error.WriteLine("La compilación falló; no se arrancó ningún componente.");
            await StopMailpitAsync(layout);
            return 1;
        }

        var processes = new List<(Component Component, Process Process)>();
        // El resultado dice quién pidió parar: true si fue el operador con Ctrl+C, false si
        // un componente terminó solo (por ejemplo, porque falta una clave, RS-35).
        var stopping = new TaskCompletionSource<bool>();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stopping.TrySetResult(true);
        };

        // SIGTERM (un "kill" o cerrar la terminal) también detiene todo, para que Mailpit no
        // quede corriendo con los correos de la demostración. En Windows, .NET lo asocia al
        // cierre de la consola.
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            stopping.TrySetResult(true);
        });

        foreach (var component in Components.All(layout, keysPathOverride))
        {
            var process = StartComponent(component);
            processes.Add((component, process));
            _ = process.WaitForExitAsync().ContinueWith(_ =>
            {
                if (stopping.TrySetResult(false))
                {
                    Console.Error.WriteLine($"[{component.Name}] terminó con el código {process.ExitCode}; se detiene todo.");
                }
            });
        }

        Console.WriteLine("Identidad https://localhost:7101 · Web https://localhost:7102 · API https://localhost:7103 · Ataque https://localhost:7199 y http://127.0.0.1:7198");
        Console.WriteLine("Ctrl+C para detener todo.");

        var stoppedByOperator = await stopping.Task;

        Console.WriteLine("Deteniendo...");
        foreach (var (_, process) in processes)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }

        await StopMailpitAsync(layout);
        return stoppedByOperator ? 0 : 1;
    }

    private static Process StartComponent(Component component)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            // La carpeta del proyecto, como hacen Visual Studio y Rider: ahí busca ASP.NET
            // Core los appsettings y wwwroot (dotnet run conserva la carpeta de quien lo llama).
            WorkingDirectory = component.ProjectDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "run", "--no-build", "--launch-profile", Components.LaunchProfile })
        {
            startInfo.ArgumentList.Add(arg);
        }

        foreach (var (key, value) in component.Environment)
        {
            startInfo.Environment[key] = value;
        }

        var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, e) => WritePrefixed(Console.Out, component.Name, e.Data);
        process.ErrorDataReceived += (_, e) => WritePrefixed(Console.Error, component.Name, e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private static void WritePrefixed(TextWriter writer, string name, string? line)
    {
        if (line is not null)
        {
            writer.WriteLine($"[{name}] {line}");
        }
    }

    private static Task StopMailpitAsync(RepositoryLayout layout) =>
        RunToCompletionAsync("docker", ["stop", Mailpit.ContainerName], layout.Root, quiet: true);

    private static async Task<int> RunToCompletionAsync(
        string fileName, IReadOnlyList<string> arguments, string workingDirectory, bool quiet = false)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = quiet,
            RedirectStandardError = quiet,
        };
        foreach (var arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        try
        {
            using var process = Process.Start(startInfo)!;
            if (quiet)
            {
                // Se leen las salidas para que el proceso no se bloquee con el búfer lleno.
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                await Task.WhenAll(stdout, stderr);
            }

            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine($"No se encontró el programa \"{fileName}\".");
            return 1;
        }
    }
}
