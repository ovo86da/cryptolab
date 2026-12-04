// Archivos de la interfaz que la web y el servidor de identidad comparten copiados (T18d):
// la hoja de estilos, los íconos y el componente de mensajes. Si una copia cambia sola,
// las dos partes de la demostración dejan de verse como una sola aplicación.
using CryptoLab.Tool;

namespace CryptoLab.Tests.Hosting;

public class SharedUiFilesTests
{
    [Theory]
    [InlineData("wwwroot/cryptolab.css")]
    [InlineData("Components/Layout/Icon.razor")]
    [InlineData("Components/Layout/Notice.razor")]
    public void SharedFile_WebAndIdentityCopies_AreIdentical(string relativePath)
    {
        var root = RepositoryLayout.Find(AppContext.BaseDirectory)?.Root
            ?? throw new InvalidOperationException("La prueba debe correr dentro del repositorio.");
        var web = File.ReadAllBytes(Path.Combine(root, "src", "CryptoLab.Web", relativePath));
        var identity = File.ReadAllBytes(Path.Combine(root, "src", "CryptoLab.Identity", relativePath));

        Assert.True(
            web.AsSpan().SequenceEqual(identity),
            $"{relativePath} es distinto en la web y en el servidor de identidad: copia el que cambiaste en el otro.");
    }

    [Fact]
    public void Stylesheet_NoExternalResources()
    {
        // RNF-11: el laboratorio funciona sin red. Una fuente o una imagen de un CDN
        // dejaría la demostración sin estilos en un aula sin Internet.
        var root = RepositoryLayout.Find(AppContext.BaseDirectory)?.Root
            ?? throw new InvalidOperationException("La prueba debe correr dentro del repositorio.");
        var css = File.ReadAllText(Path.Combine(root, "src", "CryptoLab.Web", "wwwroot", "cryptolab.css"));

        Assert.DoesNotContain("@import", css, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http://", css, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", css, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("//cdn", css, StringComparison.OrdinalIgnoreCase);
    }
}
