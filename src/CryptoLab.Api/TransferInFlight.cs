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
public sealed class TransferInFlight
{
    private readonly ConcurrentDictionary<(string Subject, Guid Key), byte> _keys = new();
    private Func<CancellationToken, Task>? _hold;

    /// <summary>
    /// Reserva la clave. <c>false</c> si otra petición de este proceso ya la tiene: esa
    /// recibe 409 y no mueve dinero.
    /// </summary>
    public bool TryEnter(string subject, Guid key) => _keys.TryAdd((subject, key), 0);

    /// <summary>Suelta la clave al terminar, también si la petición falló.</summary>
    public void Exit(string subject, Guid key) => _keys.TryRemove((subject, key), out _);

    /// <summary>
    /// La prueba del doble clic lo usa para frenar la primera petición cuando la clave ya
    /// está en curso y todavía no hay transferencia (US-20 ❌3). En producción queda en null.
    /// </summary>
    public void HoldNextTransferForTests(Func<CancellationToken, Task>? hold) => _hold = hold;

    /// <summary>Espera el freno de la prueba, si lo hay. No se llama en el camino del 409.</summary>
    public Task WaitAsync(CancellationToken cancellationToken) =>
        _hold?.Invoke(cancellationToken) ?? Task.CompletedTask;
}
