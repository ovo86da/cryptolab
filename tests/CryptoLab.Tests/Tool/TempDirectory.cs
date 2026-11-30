// Pruebas de la herramienta local (T02): carpeta temporal propia de cada prueba, para
// que ninguna dependa del estado que deja otra ni toque ~/.cryptolab/keys.
namespace CryptoLab.Tests.Tool;

/// <summary>Carpeta temporal que se borra al terminar la prueba.</summary>
internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cryptolab-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
