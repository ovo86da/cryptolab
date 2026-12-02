// Transferencia aceptada (T14). Los rechazos no se insertan: no consumen límite ni saldo.
namespace CryptoLab.Api.Data;

/// <summary>Movimiento de dinero ya asentado, entre cuentas propias o a un tercero.</summary>
public sealed class Transfer
{
    /// <summary>Entre cuentas del mismo titular. Sin límites ni reautenticación (RF-26).</summary>
    public const string OwnAccounts = "own-accounts";

    /// <summary>A la cuenta de otra persona (RF-27).</summary>
    public const string ThirdParty = "third-party";

    /// <summary>Identificador que devuelve la API.</summary>
    public Guid Id { get; set; }

    /// <summary>Titular de la cuenta de origen. El límite diario suma todas sus cuentas (RS-27).</summary>
    public string OwnerSubject { get; set; } = "";

    /// <summary>Cuenta de la que sale el dinero.</summary>
    public Guid SourceAccountId { get; set; }

    /// <summary>Cuenta que lo recibe.</summary>
    public Guid DestinationAccountId { get; set; }

    /// <summary>Monto en centavos (RS-26).</summary>
    public long AmountCents { get; set; }

    /// <summary><see cref="OwnAccounts"/> o <see cref="ThirdParty"/>.</summary>
    public string Kind { get; set; } = "";

    /// <summary>
    /// Si se usó una reautenticación. Esas no suman al umbral de las 24 horas (RF-29):
    /// el acumulado solo mira las filas en las que esto es falso.
    /// </summary>
    public bool StepUpUsed { get; set; }

    /// <summary>Cuándo se asentó, en UTC. La ventana móvil cuenta desde aquí (RS-27).</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
