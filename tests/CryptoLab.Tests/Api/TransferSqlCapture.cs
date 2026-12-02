// Anota el SQL de la transferencia para ver la fila de bloqueo y la condición del débito (RS-28).
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CryptoLab.Tests.Api;

/// <summary>
/// Guarda el texto de cada comando que corre dentro de una transacción.
/// </summary>
/// <remarks>
/// En SQLite el <c>BEGIN IMMEDIATE</c> ya bloquea la base, así que el resultado de una carrera
/// no dice si la fila de <c>OwnerLocks</c> ni la condición del <c>UPDATE</c> están (RS-28,
/// pregunta 9). El comando sí.
/// </remarks>
internal sealed class TransferSqlCapture : DbCommandInterceptor
{
    private readonly object _gate = new();
    private readonly List<string> _inTransaction = [];

    /// <summary>Comandos ejecutados con una transacción abierta, en orden.</summary>
    public IReadOnlyList<string> InTransaction
    {
        get
        {
            lock (_gate)
            {
                return _inTransaction.ToArray();
            }
        }
    }

    /// <summary>Olvida lo anotado hasta ahora. El arranque también abre transacciones.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _inTransaction.Clear();
        }
    }

    /// <inheritdoc />
    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result)
    {
        Note(command);
        return base.NonQueryExecuting(command, eventData, result);
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Note(command);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    /// <inheritdoc />
    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        Note(command);
        return base.ReaderExecuting(command, eventData, result);
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Note(command);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    /// <inheritdoc />
    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result)
    {
        Note(command);
        return base.ScalarExecuting(command, eventData, result);
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        Note(command);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }

    private void Note(DbCommand command)
    {
        // Sin transacción es el autocommit del alta de la fila de bloqueo o de una lectura.
        // Lo que pide RS-28 es el primer comando después del BEGIN.
        if (command.Transaction is null)
        {
            return;
        }

        lock (_gate)
        {
            _inTransaction.Add(command.CommandText);
        }
    }
}

/// <summary>Frena la primera transferencia para que la segunda llegue con la clave todavía en curso.</summary>
internal sealed class PausableTransferInFlight : CryptoLab.Api.TransferInFlight
{
    private Func<CancellationToken, Task>? _hold;

    /// <summary>Lo pone la prueba del doble clic. En el resto de las pruebas queda en null.</summary>
    public void Hold(Func<CancellationToken, Task>? hold) => _hold = hold;

    /// <inheritdoc />
    public override Task WaitAsync(CancellationToken cancellationToken) =>
        _hold?.Invoke(cancellationToken) ?? Task.CompletedTask;
}
