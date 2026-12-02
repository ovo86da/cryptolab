// Cuenta del titular en la base de la API (RF-24, T13). El dinero solo se mueve con transferencias.
namespace CryptoLab.Api.Data;

/// <summary>Cuenta corriente o de ahorro de un usuario.</summary>
/// <remarks>
/// El dueño es el <c>sub</c> del access token, no un dato que mande el cliente (RS-25).
/// El número no autoriza a verla (RS-50).
/// </remarks>
public sealed class Account
{
    /// <summary>Corriente, el valor <c>checking</c> del contrato.</summary>
    public const string Checking = "checking";

    /// <summary>Ahorro, el valor <c>savings</c> del contrato.</summary>
    public const string Savings = "savings";

    /// <summary>Moneda única del laboratorio. El contrato la fija en <c>USD</c>.</summary>
    public const string CurrencyCode = "USD";

    /// <summary>Tope del nombre que se enmascara. No es un control: el nombre completo no se devuelve.</summary>
    public const int HolderNameMaxLength = 120;

    /// <summary>Identificador que usa la API. No es el número de cuenta.</summary>
    public Guid Id { get; set; }

    /// <summary>Sujeto (<c>sub</c>) del access token. El mismo valor que el usuario en el servidor de identidad.</summary>
    public string OwnerSubject { get; set; } = "";

    /// <summary>Diez dígitos, no secuenciales (RF-24).</summary>
    public string Number { get; set; } = "";

    /// <summary><see cref="Checking"/> o <see cref="Savings"/>.</summary>
    public string Kind { get; set; } = "";

    /// <summary>Saldo en centavos de USD (RS-26). Nunca un decimal.</summary>
    public long BalanceCents { get; set; }

    /// <summary>
    /// Nombre del titular, para enmascararlo en la consulta y en el historial (RF-27).
    /// No sale completo por la API.
    /// </summary>
    public string HolderName { get; set; } = "";
}
