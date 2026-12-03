// Montos de la interfaz: centavos en la API, texto USD 1.234,56 en la web (RNF-01, RS-26).
using System.Globalization;
using System.Text;

namespace CryptoLab.Web;

/// <summary>Formatea y lee montos en el texto de la interfaz.</summary>
/// <remarks>
/// El contrato guarda centavos enteros. La pantalla usa el punto de miles y la coma
/// decimal, como <c>USD 1.234,56</c> (RNF-01). No depende de la cultura del servidor:
/// un equipo en inglés mostraría <c>1,234.56</c> y el ejemplo del requisito no coincidiría.
/// </remarks>
public static class MoneyText
{
    /// <summary>Texto de un monto en centavos. <c>123456</c> es <c>USD 1.234,56</c>.</summary>
    public static string Format(long cents)
    {
        if (cents == long.MinValue)
        {
            // El absoluto no cabe en un long. No es un saldo que la API pueda devolver (RS-26).
            throw new ArgumentOutOfRangeException(nameof(cents));
        }

        var sign = cents < 0 ? "-" : "";
        var absolute = Math.Abs(cents);
        var units = absolute / 100;
        var fraction = absolute % 100;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{sign}USD {Group(units)},{fraction:00}");
    }

    /// <summary>
    /// Lee un monto escrito por la persona. Acepta <c>50</c>, <c>50,00</c> y <c>1.234,56</c>.
    /// Rechaza notación científica, más de dos decimales, cero y negativos (RS-26).
    /// </summary>
    public static bool TryParse(string? text, out long cents)
    {
        cents = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (value.StartsWith("USD", StringComparison.OrdinalIgnoreCase))
        {
            value = value[3..].Trim();
        }

        // 1e5 y un signo no son el formato de la pantalla. El deserializador de la API
        // también los rechaza; aquí no se llega a mandar un double (US-18 ❌4, RS-26).
        if (value.Length == 0
            || value.Contains('e')
            || value.Contains('E')
            || value.Contains('+')
            || value.Contains('-')
            || value.Contains(' '))
        {
            return false;
        }

        var comma = value.IndexOf(',');
        if (comma != value.LastIndexOf(','))
        {
            return false;
        }

        var whole = comma < 0 ? value : value[..comma];
        var fraction = comma < 0 ? "" : value[(comma + 1)..];
        if (fraction.Length is not (0 or 2) || !fraction.All(char.IsAsciiDigit))
        {
            return false;
        }

        if (!TryReadWhole(whole, out var units))
        {
            return false;
        }

        var fractional = fraction.Length == 0
            ? 0
            : int.Parse(fraction, NumberStyles.None, CultureInfo.InvariantCulture);
        if (units > (long.MaxValue - fractional) / 100)
        {
            return false;
        }

        cents = (units * 100) + fractional;
        return cents >= 1;
    }

    /// <summary>Instante UTC para el atributo <c>datetime</c>. La zona la pone el navegador (RNF-01).</summary>
    public static string IsoUtc(DateTimeOffset instant) =>
        instant.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>Texto de reserva si el navegador no ejecuta el script de la hora local.</summary>
    public static string UtcLabel(DateTimeOffset instant) =>
        instant.ToUniversalTime().ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";

    private static string Group(long units)
    {
        var digits = units.ToString(CultureInfo.InvariantCulture);
        if (digits.Length <= 3)
        {
            return digits;
        }

        var builder = new StringBuilder(digits.Length + (digits.Length / 3));
        var lead = digits.Length % 3;
        if (lead > 0)
        {
            builder.Append(digits.AsSpan(0, lead));
        }

        for (var index = lead; index < digits.Length; index += 3)
        {
            if (builder.Length > 0)
            {
                builder.Append('.');
            }

            builder.Append(digits.AsSpan(index, 3));
        }

        return builder.ToString();
    }

    private static bool TryReadWhole(string whole, out long units)
    {
        units = 0;
        if (whole.Length == 0 || whole[0] == '.')
        {
            return false;
        }

        var parts = whole.Split('.');
        if (parts.Any(part => part.Length == 0 || !part.All(char.IsAsciiDigit)))
        {
            return false;
        }

        if (parts.Length > 1)
        {
            if (parts[0].Length is < 1 or > 3)
            {
                return false;
            }

            for (var index = 1; index < parts.Length; index++)
            {
                if (parts[index].Length != 3)
                {
                    return false;
                }
            }
        }

        var digits = string.Concat(parts);
        return long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out units);
    }
}
