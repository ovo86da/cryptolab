// Componente que arranca: el nombre de Data Protection y si lee los .key dependen de él (T03).
namespace CryptoLab.Common;

/// <summary>Componente de este proceso. El enum no se puede registrar solo en DI.</summary>
public sealed class CryptoLabRuntime
{
    /// <summary>Fija el componente que está arrancando.</summary>
    public CryptoLabRuntime(CryptoLabComponent component) => Component = component;

    /// <summary>Identidad, web o API.</summary>
    public CryptoLabComponent Component { get; }
}

/// <summary>Uno de los tres procesos de CryptoLab (ADR 0001).</summary>
public enum CryptoLabComponent
{
    /// <summary>Servidor de identidad. Es el único que lee <c>master.key</c> y <c>pepper.key</c> (RS-35).</summary>
    Identity,

    /// <summary>Web (BFF).</summary>
    Web,

    /// <summary>API de cuentas y transferencias.</summary>
    Api,
}

/// <summary>Nombre de aplicación de Data Protection de cada componente (RS-57).</summary>
public static class CryptoLabComponentNames
{
    /// <summary>
    /// Nombre propio del componente. Aísla lo que cifra Data Protection: una cookie
    /// del servidor de identidad no se puede abrir con el anillo de la web o de la API.
    /// </summary>
    public static string ApplicationName(this CryptoLabComponent component) => component switch
    {
        CryptoLabComponent.Identity => "CryptoLab.Identity",
        CryptoLabComponent.Web => "CryptoLab.Web",
        CryptoLabComponent.Api => "CryptoLab.Api",
        _ => throw new ArgumentOutOfRangeException(nameof(component)),
    };
}
