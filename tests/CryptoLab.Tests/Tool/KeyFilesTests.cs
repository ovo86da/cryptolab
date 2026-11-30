// Pruebas de "keys init" (T02): no sobrescribe una clave y la crea solo para el dueño
// (RS-35, RS-58; US-22 ❌12).
using System.Buffers.Text;
using CryptoLab.Tool;

namespace CryptoLab.Tests.Tool;

public class KeyFilesTests
{
    [Fact]
    public void Init_EmptyDirectory_CreatesThreeRandomKeysWithOwnerOnlyMode()
    {
        // US-22 ❌12 (segunda parte): una clave recién creada no la puede leer otro usuario
        // de la máquina; en macOS y Linux queda con 600. En Windows no se comprueba el modo:
        // es la limitación documentada de RS-35.
        using var temp = new TempDirectory();
        var keysPath = Path.Combine(temp.Path, "keys");

        var result = KeyFiles.Init(keysPath);

        Assert.True(result.Succeeded);
        Assert.Equal(3, result.Created.Count);
        var contents = new List<string>();
        foreach (var name in KeyFiles.FileNames)
        {
            var path = Path.Combine(keysPath, name);
            var content = File.ReadAllText(path);
            Assert.Equal(KeyFiles.KeySizeBytes, Base64Url.DecodeFromChars(content).Length);
            contents.Add(content);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }
        }

        Assert.Equal(3, contents.Distinct().Count());
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(KeyFiles.KeyDirectoryMode, File.GetUnixFileMode(keysPath));
        }
    }

    [Theory]
    [InlineData(KeyFiles.MasterKeyFileName)]
    [InlineData(KeyFiles.PepperKeyFileName)]
    [InlineData(KeyFiles.WebClientSecretFileName)]
    public void Init_ExistingKeyFile_RefusesAndLeavesFilesUnchanged(string existingName)
    {
        // US-22 ❌12: alguien vuelve a ejecutar "keys init" con una clave ya creada. Si la
        // sobrescribiera, las semillas TOTP y los hashes cifrados con la anterior quedarían
        // ilegibles. Debe negarse, no cambiar el archivo y no crear los que faltan (eso sería
        // generar una clave nueva en silencio, RS-35).
        using var temp = new TempDirectory();
        var existingPath = Path.Combine(temp.Path, existingName);
        var original = "clave-ficticia-de-prueba"u8.ToArray();
        File.WriteAllBytes(existingPath, original);
        var originalWriteTime = File.GetLastWriteTimeUtc(existingPath);

        var result = KeyFiles.Init(temp.Path);

        Assert.False(result.Succeeded);
        Assert.Empty(result.Created);
        Assert.Equal([existingPath], result.AlreadyExisting);
        Assert.Equal(original, File.ReadAllBytes(existingPath));
        Assert.Equal(originalWriteTime, File.GetLastWriteTimeUtc(existingPath));
        foreach (var name in KeyFiles.FileNames.Where(name => name != existingName))
        {
            Assert.False(File.Exists(Path.Combine(temp.Path, name)));
        }
    }

    [Fact]
    public void Init_RunTwice_SecondRunKeepsFirstKeys()
    {
        // US-22 ❌12: el mismo comando ejecutado dos veces (por ejemplo, al copiar las
        // instrucciones del README antes de cada clase) no cambia ninguna clave.
        using var temp = new TempDirectory();
        Assert.True(KeyFiles.Init(temp.Path).Succeeded);
        var before = KeyFiles.FileNames.Select(name => File.ReadAllText(Path.Combine(temp.Path, name))).ToList();

        var second = KeyFiles.Init(temp.Path);

        Assert.False(second.Succeeded);
        Assert.Equal(3, second.AlreadyExisting.Count);
        var after = KeyFiles.FileNames.Select(name => File.ReadAllText(Path.Combine(temp.Path, name))).ToList();
        Assert.Equal(before, after);
    }
}
