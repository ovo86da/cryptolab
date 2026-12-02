// Claves de idempotencia que todavía no terminaron (RS-29).
using System.Collections.Concurrent;

namespace CryptoLab.Api;

/// <summary>
/// Marca una clave mientras su transferencia sigue abierta, para responder 409 sin ejecutarla.
/// </summary>
/// <remarks>
/// SQLite no muestra la fila hasta el commit, y para entonces la transferencia ya terminó:
/// la otra petición esperaría el bloqueo y recibiría el resultado, no un 409. Este conjunto
/// vive en el proceso y cubre esa ventana (US-20 ❌3). El índice único de la base sigue siendo
/// el que impide dos transferencias si el proceso se reinicia a mitad.
/// </remarks>
public class TransferInFlight
{
    private readonly ConcurrentDictionary<(string Subject, Guid Key), byte> _keys = new();

    /// <summary>
    /// Reserva la clave. <c>false</c> si otra petición de este proceso ya la tiene: esa
    /// recibe 409 y no mueve dinero.
    /// </summary>
    public bool TryEnter(string subject, Guid key) => _keys.TryAdd((subject, key), 0);

    /// <summary>Suelta la clave al terminar, también si la petición falló.</summary>
    public void Exit(string subject, Guid key) => _keys.TryRemove((subject, key), out _);

    /// <summary>
    /// Espera antes de abrir la transacción. En producción no espera. Una prueba puede
    /// sustituir el servicio para observar el 409 del doble clic (US-20 ❌3). No se llama
    /// en el camino que ya encontró la clave en curso.
    /// </summary>
    public virtual Task WaitAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
