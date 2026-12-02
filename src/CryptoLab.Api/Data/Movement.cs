// Movimiento de una cuenta (RF-30, T13). La API no lo edita ni lo borra (RS-30).
namespace CryptoLab.Api.Data;

/// <summary>Cargo o abono ya asentado. Las transferencias lo insertan; esta tarea solo lo lee.</summary>
public sealed class Movement
{
    /// <summary>Cargo, el valor <c>debit</c> del contrato.</summary>
    public const string Debit = "debit";

    /// <summary>Abono, el valor <c>credit</c> del contrato.</summary>
    public const string Credit = "credit";

    /// <summary>Tope de la descripción. El contrato la corta en 140 caracteres.</summary>
    public const int DescriptionMaxLength = 140;

    /// <summary>Identificador del movimiento.</summary>
    public Guid Id { get; set; }

    /// <summary>Cuenta a la que pertenece. El historial ajeno no se distingue de una cuenta inexistente (RS-30).</summary>
    public Guid AccountId { get; set; }

    /// <summary>Cuándo se asentó, en UTC. La web lo muestra en hora local.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary><see cref="Debit"/> o <see cref="Credit"/>.</summary>
    public string Kind { get; set; } = "";

    /// <summary>Monto en centavos, siempre positivo. El signo lo da <see cref="Kind"/>.</summary>
    public long AmountCents { get; set; }

    /// <summary>Titular enmascarado de la contraparte, por ejemplo <c>Br*** T.</c>.</summary>
    public string CounterpartyMaskedHolder { get; set; } = "";

    /// <summary>Últimos cuatro dígitos de la cuenta de la contraparte.</summary>
    public string CounterpartyAccountLast4 { get; set; } = "";

    /// <summary>Saldo de esta cuenta después del movimiento, en centavos.</summary>
    public long BalanceAfterCents { get; set; }

    /// <summary>Texto del usuario, si lo hay. Como máximo <see cref="DescriptionMaxLength"/> caracteres.</summary>
    public string? Description { get; set; }
}
