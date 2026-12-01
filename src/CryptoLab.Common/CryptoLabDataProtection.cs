// Anillo de Data Protection que solo vive en memoria, con el nombre del componente (RS-57, T03).
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CryptoLab.Common;

/// <summary>
/// <see cref="IDataProtectionProvider"/> efímero cuyo primer propósito es el nombre del componente.
/// </summary>
/// <remarks>
/// <para>
/// Por verificar en T03, comprobado con Microsoft.AspNetCore.App 10.0.15. La API pública
/// que deja las claves solo en memoria es <see cref="EphemeralDataProtectionProvider"/>
/// (<c>UseEphemeralDataProtectionProvider</c>). Su anillo no persiste: al salir el proceso,
/// lo cifrado con él deja de poder descifrarse (documentación de la clase y de
/// <c>UseEphemeralDataProtectionProvider</c>). La autenticación por cookies sí lo usa:
/// <c>PostConfigureCookieAuthenticationOptions</c> toma el <see cref="IDataProtectionProvider"/>
/// de DI y cifra la cookie con el propósito fijo
/// <c>Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware</c>.
/// Una prueba de esta tarea firma una cookie y la vuelve a leer en el mismo proceso.
/// </para>
/// <para>
/// <c>SetApplicationName</c> no alcanza. El código de
/// <c>EphemeralDataProtectionProvider</c> (aspnetcore 10.0.15) construye un
/// <c>EphemeralKeyRing</c> en memoria y no lee
/// <c>DataProtectionOptions.ApplicationDiscriminator</c>. Por eso el nombre del componente
/// entra como primer propósito: queda en el dato autenticado y la web no abre una cookie
/// de identidad aunque compartieran proceso.
/// </para>
/// <para>
/// Quitar solo el proveedor no basta. <c>AddDataProtection</c> registra
/// <c>DataProtectionHostedService</c>, y ese servicio al arrancar escribe una clave en
/// <c>LOCALAPPDATA/ASP.NET/DataProtection-Keys</c> (en macOS, también si
/// <c>IDataProtectionProvider</c> ya es el efímero; se vio el archivo <c>key-*.xml</c>).
/// <see cref="CryptoLabDataProtection.AddEphemeralDataProtection"/> lo quita para que no
/// queden claves de Data Protection en disco (RS-57).
/// </para>
/// </remarks>
public sealed class ApplicationNamedEphemeralDataProtectionProvider : IDataProtectionProvider
{
    private readonly IDataProtectionProvider _root;
    private readonly string _applicationName;

    /// <summary>Cifra con un anillo efímero propio de <paramref name="applicationName"/>.</summary>
    public ApplicationNamedEphemeralDataProtectionProvider(IDataProtectionProvider root, string applicationName)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationName);
        _root = root;
        _applicationName = applicationName;
    }

    /// <summary>Antepone el nombre del componente al propósito que pide el llamador.</summary>
    public IDataProtector CreateProtector(string purpose)
    {
        ArgumentException.ThrowIfNullOrEmpty(purpose);
        return _root.CreateProtector(_applicationName).CreateProtector(purpose);
    }
}

/// <summary>Registra el anillo efímero y evita que el arranque escriba claves en disco.</summary>
public static class CryptoLabDataProtection
{
    /// <summary>
    /// Sustituye el proveedor de Data Protection por uno efímero con el nombre del componente.
    /// </summary>
    /// <remarks>
    /// Hay que llamarlo después de Identity o de las cookies: ambos ejecutan
    /// <c>AddDataProtection</c>, que volvería a registrar el proveedor con almacén en disco.
    /// </remarks>
    public static void AddEphemeralDataProtection(IServiceCollection services, CryptoLabComponent component)
    {
        ArgumentNullException.ThrowIfNull(services);

        var applicationName = component.ApplicationName();
        // Deja el discriminador configurado para quien lea DataProtectionOptions. El anillo
        // efímero no lo usa; el aislamiento real lo hace ApplicationNamedEphemeralDataProtectionProvider.
        services.AddDataProtection().SetApplicationName(applicationName);

        services.RemoveAll<IDataProtectionProvider>();
        services.AddSingleton<IDataProtectionProvider>(serviceProvider =>
            new ApplicationNamedEphemeralDataProtectionProvider(
                new EphemeralDataProtectionProvider(serviceProvider.GetRequiredService<ILoggerFactory>()),
                applicationName));

        // DataProtectionHostedService es interno. Se reconoce por el nombre para no depender
        // de un tipo que el paquete no expone. Si se queda, al arrancar persiste una clave.
        var hostedServices = services
            .Where(descriptor => descriptor.ServiceType == typeof(IHostedService)
                && descriptor.ImplementationType?.Name == "DataProtectionHostedService")
            .ToList();
        foreach (var descriptor in hostedServices)
        {
            services.Remove(descriptor);
        }
    }
}
