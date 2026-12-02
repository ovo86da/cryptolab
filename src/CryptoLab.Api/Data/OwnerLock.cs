// Fila de bloqueo del titular (RS-28, pregunta 22). Una por sujeto, en la base de la API.
namespace CryptoLab.Api.Data;

/// <summary>La transacción de la transferencia la actualiza antes de sumar las últimas 24 horas.</summary>
/// <remarks>
/// El saldo cabe en una sentencia con condición. El límite diario y el umbral no: salen de
/// muchas filas. Sin esta fila, dos peticiones leerían el mismo acumulado y las dos pasarían.
/// </remarks>
public sealed class OwnerLock
{
    /// <summary>El <c>sub</c> del access token.</summary>
    public string Subject { get; set; } = "";

    /// <summary>Contador que la transacción incrementa. El valor no decide nada: serializa.</summary>
    public long Token { get; set; }
}
