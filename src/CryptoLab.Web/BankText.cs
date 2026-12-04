// Textos fijos de cuentas y transferencias. No se copia al HTML un valor que no reconocemos.
namespace CryptoLab.Web;

/// <summary>Etiquetas de la interfaz a partir de los valores del contrato.</summary>
public static class BankText
{
    /// <summary>Corriente o ahorro. Otro valor no se escribe: vendría de fuera del contrato.</summary>
    public static string Kind(string? kind) => kind switch
    {
        "checking" => "Corriente",
        "savings" => "Ahorro",
        _ => "Cuenta",
    };

    /// <summary>Cargo o abono.</summary>
    public static string Movement(string? kind) => kind switch
    {
        "debit" => "Cargo",
        "credit" => "Abono",
        _ => "Movimiento",
    };

    /// <summary>Diez dígitos, o un guion si el número no cumple el contrato.</summary>
    public static string Number(string? number) =>
        IsAccountNumber(number) ? number! : "—";

    /// <summary>
    /// Número con solo los últimos cuatro dígitos, como <c>•••• 3746</c>, o un guion.
    /// </summary>
    /// <remarks>
    /// En las tarjetas de Mis cuentas (T18d). La pantalla se proyecta en clase y el número
    /// completo no hace falta para reconocer la cuenta: con cuatro dígitos basta, como en
    /// el titular enmascarado de la confirmación (RF-27).
    /// </remarks>
    public static string MaskedNumber(string? number) =>
        IsAccountNumber(number) ? "•••• " + number![^4..] : "—";

    /// <summary>Monto de un movimiento con signo: un cargo resta y un abono suma.</summary>
    /// <remarks>El contrato da el monto en positivo y el tipo aparte (openapi.yaml, Movement).</remarks>
    public static string SignedAmount(string? kind, long amountCents) => kind switch
    {
        "debit" => "− " + MoneyText.Format(amountCents),
        "credit" => "+ " + MoneyText.Format(amountCents),
        _ => MoneyText.Format(amountCents),
    };

    /// <summary>Etiqueta de una cuenta propia en un desplegable o en el resumen.</summary>
    public static string AccountLabel(string? kind, string? number)
    {
        var name = Kind(kind);
        return IsAccountNumber(number) ? name + " · " + number : name;
    }

    /// <summary>Mensaje de un código fijo del formulario. Un código desconocido no se refleja.</summary>
    public static string? FormError(string? code) => code switch
    {
        "amount" => "El monto no es válido. Escríbelo como 1.234,56.",
        "destination" => "El destino no está disponible.",
        "lookups" => "Demasiadas consultas del titular. Espera un momento.",
        "accounts" => "Elige dos cuentas tuyas distintas.",
        "source" => "La cuenta de origen no está disponible.",
        "session" => "No se pudo usar la sesión para hablar con el banco.",
        "bank" => "No se pudo consultar el banco.",
        _ => null,
    };

    /// <summary>El número de cuenta del contrato: diez dígitos (openapi.yaml).</summary>
    public static bool IsAccountNumber(string? number) =>
        number is { Length: 10 } && number.All(char.IsAsciiDigit);
}
