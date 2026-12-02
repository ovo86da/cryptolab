// Lee el cuerpo de POST /v1/transfers sin redondear el monto (RS-26, US-18 ❌4).
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CryptoLab.Api.Data;

namespace CryptoLab.Api;

/// <summary>Campos ya comprobados de una transferencia. El monto es un entero de centavos.</summary>
/// <param name="SourceAccountId">Cuenta de origen.</param>
/// <param name="DestinationAccountNumber">Diez dígitos.</param>
/// <param name="AmountCents">Centavos, al menos 1.</param>
/// <param name="Description">Texto del usuario, si vino. Puede superar 140: eso se decide después de la idempotencia.</param>
public sealed record TransferInput(
    Guid SourceAccountId,
    string DestinationAccountNumber,
    long AmountCents,
    string? Description)
{
    /// <summary>
    /// SHA-256 de origen, destino y monto. No entra el JSON ni la descripción: dos cuerpos
    /// con los mismos tres campos son la misma operación aunque cambien los espacios (RS-29).
    /// </summary>
    public byte[] Hash()
    {
        var canonical = string.Join(
            '|',
            SourceAccountId.ToString("D"),
            DestinationAccountNumber,
            AmountCents.ToString(CultureInfo.InvariantCulture));
        return SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
    }
}

/// <summary>Resultado de leer el JSON. Los errores de formato se distinguen del origen ajeno.</summary>
public sealed class TransferPayload
{
    private static readonly HashSet<string> KnownProperties = new(StringComparer.Ordinal)
    {
        "sourceAccountId",
        "destinationAccountNumber",
        "amountCents",
        "description",
    };

    /// <summary>El JSON no es un objeto, o no se pudo leer.</summary>
    public bool Malformed { get; private init; }

    /// <summary>Hay un <c>sourceAccountId</c> que es un UUID.</summary>
    public bool HasSourceAccount { get; private init; }

    /// <summary>Cuenta de origen, si <see cref="HasSourceAccount"/>.</summary>
    public Guid SourceAccountId { get; private init; }

    /// <summary>El monto no es un entero que quepa en <c>long</c>, o falta.</summary>
    public bool AmountRejectedByDeserializer { get; private init; }

    /// <summary>El monto es un entero, pero es menor que 1 centavo.</summary>
    public bool AmountBelowMinimum { get; private init; }

    /// <summary>Entero en centavos, cuando el deserializador lo aceptó.</summary>
    public long AmountCents { get; private init; }

    /// <summary>El destino no cumple <c>^[0-9]{10}$</c>.</summary>
    public bool DestinationRejected { get; private init; }

    /// <summary>Diez dígitos, si el formato es válido.</summary>
    public string DestinationAccountNumber { get; private init; } = "";

    /// <summary>La descripción no es un texto ni null, o pasa de 140 caracteres.</summary>
    public bool DescriptionRejected { get; private init; }

    /// <summary>Descripción, si vino como texto de hasta 140 caracteres. Vacía se guarda como null.</summary>
    public string? Description { get; private init; }

    /// <summary>El contrato no admite propiedades de más (<c>additionalProperties: false</c>).</summary>
    public bool HasExtraProperties { get; private init; }

    /// <summary>Lee el cuerpo. Un número con decimales o en notación científica no es un <c>long</c>.</summary>
    /// <remarks>
    /// <c>JsonSerializer.Deserialize&lt;long&gt;</c> lanza <see cref="JsonException"/> para
    /// <c>50.5</c> y para <c>1e5</c> (System.Text.Json en .NET 10). <c>TryGetInt64</c> también
    /// devuelve false. Por eso el monto no se redondea ni se interpreta como double (RS-26).
    /// </remarks>
    public static TransferPayload Read(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            return new TransferPayload { Malformed = true };
        }

        var extra = false;
        Guid source = default;
        var hasSource = false;
        var amountRejected = false;
        var amountBelow = false;
        long amount = 0;
        var sawAmount = false;
        var destinationRejected = false;
        var destination = "";
        var sawDestination = false;
        var descriptionRejected = false;
        string? description = null;

        foreach (var property in body.EnumerateObject())
        {
            if (!KnownProperties.Contains(property.Name))
            {
                extra = true;
                continue;
            }

            switch (property.Name)
            {
                case "sourceAccountId":
                    hasSource = property.Value.ValueKind == JsonValueKind.String
                        && Guid.TryParseExact(property.Value.GetString(), "D", out source);
                    break;
                case "amountCents":
                    sawAmount = true;
                    if (!TryReadAmount(property.Value, out amount))
                    {
                        amountRejected = true;
                    }
                    else if (amount < 1)
                    {
                        amountBelow = true;
                    }

                    break;
                case "destinationAccountNumber":
                    sawDestination = true;
                    if (property.Value.ValueKind != JsonValueKind.String
                        || property.Value.GetString() is not string number
                        || !IsAccountNumber(number))
                    {
                        destinationRejected = true;
                    }
                    else
                    {
                        destination = number;
                    }

                    break;
                case "description":
                    if (property.Value.ValueKind == JsonValueKind.Null)
                    {
                        description = null;
                    }
                    else if (property.Value.ValueKind != JsonValueKind.String
                        || property.Value.GetString() is not string text
                        || text.Length > Movement.DescriptionMaxLength)
                    {
                        descriptionRejected = true;
                    }
                    else
                    {
                        description = text.Length == 0 ? null : text;
                    }

                    break;
            }
        }

        if (!hasSource || !sawAmount || !sawDestination)
        {
            return new TransferPayload
            {
                HasSourceAccount = hasSource,
                SourceAccountId = source,
                AmountRejectedByDeserializer = !sawAmount || amountRejected,
                AmountBelowMinimum = amountBelow,
                AmountCents = amount,
                DestinationRejected = !sawDestination || destinationRejected,
                DestinationAccountNumber = destination,
                DescriptionRejected = descriptionRejected,
                Description = description,
                HasExtraProperties = extra,
            };
        }

        return new TransferPayload
        {
            HasSourceAccount = true,
            SourceAccountId = source,
            AmountRejectedByDeserializer = amountRejected,
            AmountBelowMinimum = amountBelow,
            AmountCents = amount,
            DestinationRejected = destinationRejected,
            DestinationAccountNumber = destination,
            DescriptionRejected = descriptionRejected,
            Description = description,
            HasExtraProperties = extra,
        };
    }

    /// <summary>
    /// <c>true</c> si el deserializador acepta el token como <c>long</c>. Un decimal o
    /// <c>1e5</c> devuelve false: no se convierten a double (US-18 ❌4).
    /// </summary>
    public static bool TryReadAmount(JsonElement element, out long amount)
    {
        amount = 0;
        if (element.ValueKind != JsonValueKind.Number)
        {
            return false;
        }

        try
        {
            amount = element.Deserialize<long>();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>El patrón <c>AccountNumber</c> del contrato.</summary>
    public static bool IsAccountNumber(string number) =>
        number.Length == AccountNumbers.DigitCount && number.All(char.IsAsciiDigit);

    /// <summary>Datos listos para la transacción. Solo si el formato ya pasó.</summary>
    public TransferInput ToInput() =>
        new(SourceAccountId, DestinationAccountNumber, AmountCents, Description);
}
