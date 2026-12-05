// Configuración de cada componente en las pruebas (nota de T20). Los tres proyectos
// web tienen su appsettings.json y, en la carpeta de salida de las pruebas, quedaba
// uno solo: el último que copiaba MSBuild. Un host de la API podía arrancar con la
// cadena de conexión o los niveles de log del servidor de identidad.
using CryptoLab.Common;
using CryptoLab.Tool;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.FileProviders;

namespace CryptoLab.Tests.Hosting;

/// <summary>Hace que el host de una prueba lea los appsettings de su propio proyecto.</summary>
internal static class ComponentSettings
{
    /// <summary>
    /// Reemplaza las fuentes <c>appsettings.json</c> y <c>appsettings.{entorno}.json</c> que
    /// <c>WebApplication.CreateBuilder</c> buscó en la carpeta de las pruebas por las de
    /// <c>src/&lt;componente&gt;</c>, en el mismo lugar de la lista.
    /// </summary>
    /// <remarks>
    /// El orden importa: lo que la prueba agrega después (la colección en memoria de
    /// <see cref="CryptoLabConfiguration"/>) sigue ganando. El archivo del entorno es el
    /// del entorno que la prueba fijó en el builder, como en el proceso real, que carga
    /// <c>appsettings.Development.json</c> en Development.
    /// </remarks>
    public static void UseComponentSettings(this WebApplicationBuilder builder, CryptoLabComponent component)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var directory = ProjectDirectory(component);
        var sources = builder.Configuration.Sources;
        var first = -1;
        for (var index = sources.Count - 1; index >= 0; index--)
        {
            if (sources[index] is JsonConfigurationSource { Path: { } path }
                && path.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase))
            {
                sources.RemoveAt(index);
                first = index;
            }
        }

        // Sin fuentes JSON (una prueba vació la configuración) no se agrega ninguna.
        if (first < 0)
        {
            return;
        }

        var provider = new PhysicalFileProvider(directory);
        sources.Insert(first, Json(provider, "appsettings.json", optional: false));
        sources.Insert(
            first + 1,
            Json(provider, $"appsettings.{builder.Environment.EnvironmentName}.json", optional: true));
    }

    /// <summary>Carpeta del proyecto del componente, dentro del repositorio.</summary>
    public static string ProjectDirectory(CryptoLabComponent component)
    {
        var root = RepositoryLayout.Find(AppContext.BaseDirectory)?.Root
            ?? throw new InvalidOperationException("La prueba debe correr dentro del repositorio.");
        return Path.Combine(root, "src", component.ApplicationName());
    }

    private static JsonConfigurationSource Json(IFileProvider provider, string path, bool optional)
    {
        // Sin recarga: un FileSystemWatcher por host agota los descriptores en macOS.
        var source = new JsonConfigurationSource
        {
            FileProvider = provider,
            Path = path,
            Optional = optional,
            ReloadOnChange = false,
        };
        source.ResolveFileProvider();
        return source;
    }
}
