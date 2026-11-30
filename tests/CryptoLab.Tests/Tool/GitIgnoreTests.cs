// Prueba local (T02): los archivos de claves y el secreto del cliente nunca entran en Git
// (RS-35, RS-58; US-22 ❌13). Corre git, así que necesita el repositorio clonado.
using System.Diagnostics;
using CryptoLab.Tool;

namespace CryptoLab.Tests.Tool;

public class GitIgnoreTests
{
    [Theory]
    [InlineData("master.key")]
    [InlineData("pepper.key")]
    [InlineData("web-client.secret")]
    [InlineData("src/CryptoLab.Identity/master.key")]
    [InlineData("src/CryptoLab.Web/web-client.secret")]
    [InlineData("data/identity.db")]
    public void CheckIgnore_SecretOrDatabasePath_IsIgnored(string relativePath)
    {
        // US-22 ❌13: alguien copia una clave dentro del repositorio (en la raíz o junto a
        // un proyecto) y hace "git add .". Git debe ignorarla. Las bases de data/ tampoco
        // se suben: tienen usuarios y hashes de prueba.
        var root = RepoRoot();

        var (exitCode, output) = Git(root, "check-ignore", "--verbose", relativePath);

        // 0 = ignorado; 1 = no ignorado. git check-ignore también responde 1 para un archivo
        // ya versionado, así que esta prueba falla si alguien hizo commit de uno.
        Assert.True(exitCode == 0, $"Git no ignora {relativePath}. Salida: {output}");
    }

    [Fact]
    public void LsFiles_KeyOrSecretFiles_NoneTracked()
    {
        // US-22 ❌13: un .key o un .secret que llegó a un commit antes de la regla del
        // .gitignore seguiría en el repositorio aunque ahora esté ignorado.
        var root = RepoRoot();

        var (exitCode, output) = Git(root, "ls-files", "--", "*.key", "*.secret");

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, output.Trim());
    }

    private static string RepoRoot() =>
        RepositoryLayout.Find(AppContext.BaseDirectory)?.Root
        ?? throw new InvalidOperationException("La prueba debe correr dentro del repositorio.");

    private static (int ExitCode, string Output) Git(string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return (process.ExitCode, stdout.Result + stderr.Result);
    }
}
