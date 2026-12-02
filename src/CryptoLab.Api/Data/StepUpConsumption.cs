// Consumo de una reautenticación en la API (T15, RS-14). Una pareja sub + auth_time, una vez.
namespace CryptoLab.Api.Data;

/// <summary>Prueba de step-up ya usada para una transferencia.</summary>
/// <remarks>
/// Va en la misma transacción que el dinero. Si el débito no se confirma, la fila tampoco:
/// la prueba sigue disponible para esa operación. Una segunda transferencia, aunque
/// coincida con su propio desafío, encuentra esta fila y no pasa (US-19 ❌8, ❌11).
/// </remarks>
public sealed class StepUpConsumption
{
    /// <summary>El <c>sub</c> del access token que trajo el <c>auth_time</c>.</summary>
    public string OwnerSubject { get; set; } = "";

    /// <summary>
    /// <c>auth_time</c> en segundos Unix, tal como lo emite OpenIddict (entero, POC 0001).
    /// Con el sujeto forma la clave: dos usos de la misma prueba no pueden insertarse.
    /// </summary>
    public long AuthTimeUnixSeconds { get; set; }
}
