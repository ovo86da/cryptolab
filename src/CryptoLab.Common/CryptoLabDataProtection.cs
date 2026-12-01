// Anillo de Data Protection en memoria, con el nombre del componente (RS-57, T03).
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CryptoLab.Common;

/// <summary>
/// Almacén de claves de Data Protection que solo vive en el proceso.
/// </summary>
/// <remarks>
/// El proveedor por defecto persiste en <c>~/.aspnet/DataProtection-Keys</c> (macOS y Linux)
/// si <see cref="KeyManagementOptions.XmlRepository"/> queda vacío. Este repositorio ocupa
/// ese hueco para que el anillo no toque el disco (RS-57). Al salir el proceso, las claves
/// desaparecen y las cookies dejan de servir.
/// </remarks>
public sealed class MemoryXmlRepository : IXmlRepository
{
    private readonly Lock _gate = new();
    private readonly List<XElement> _elements = [];

    /// <inheritdoc />
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        lock (_gate)
        {
            return _elements.Select(element => new XElement(element)).ToList();
        }
    }

    /// <inheritdoc />
    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        lock (_gate)
        {
            _elements.Add(new XElement(element));
        }
    }
}

/// <summary>Registra el proveedor por defecto con el anillo en memoria.</summary>
public static class CryptoLabDataProtection
{
    /// <summary>
    /// Deja Data Protection en memoria y le pone el nombre del componente.
    /// </summary>
    /// <param name="services">Colección del componente que arranca.</param>
    /// <param name="component">De ahí sale el nombre de aplicación.</param>
    /// <param name="repository">
    /// Anillo compartido. Las pruebas pasan el mismo para dos nombres; cada proceso usa el suyo.
    /// </param>
    /// <remarks>
    /// <para>
    /// <c>SetApplicationName</c> entra en el dato autenticado del proveedor por defecto. Dos
    /// componentes con el mismo anillo no descifran lo del otro. Registrarlo antes o después
    /// de las cookies da igual: <c>AddIdentityCookies</c> también llama a <c>AddDataProtection</c>,
    /// pero el repositorio de disco solo se instala si <c>XmlRepository</c> sigue vacío.
    /// </para>
    /// <para>
    /// Al crear la clave, el gestor escribe "No XML encryptor configured". El aviso dice que
    /// la clave queda en el XML sin cifrar en reposo. Aquí el XML no sale del proceso: el
    /// repositorio es memoria, no un archivo. No hay un disco que proteger, y al reiniciar
    /// el anillo ya no está (RS-57).
    /// </para>
    /// </remarks>
    public static void AddInMemoryDataProtection(
        IServiceCollection services,
        CryptoLabComponent component,
        IXmlRepository? repository = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton(repository ?? new MemoryXmlRepository());
        services.AddDataProtection().SetApplicationName(component.ApplicationName());
        services.AddOptions<KeyManagementOptions>()
            .Configure<IXmlRepository>((options, stored) => options.XmlRepository = stored);
    }
}
