// QR de la semilla TOTP, generado en el servidor (T07, RF-12). La URI no se escribe en el HTML.
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using Net.Codecrete.QrCodeGenerator;

namespace CryptoLab.Identity;

/// <summary>Clave en texto y SVG del mismo secreto, para activar la app autenticadora.</summary>
public static class TotpQr
{
    /// <summary>Nombre que ve la app autenticadora. No es un secreto.</summary>
    public const string Issuer = "CryptoLab";

    /// <summary>Clave en grupos de cuatro, para pegarla. La semilla sigue siendo la misma.</summary>
    public static string FormatKey(string unformattedKey)
    {
        var result = new StringBuilder();
        var position = 0;
        while (position + 4 < unformattedKey.Length)
        {
            result.Append(unformattedKey.AsSpan(position, 4)).Append(' ');
            position += 4;
        }

        if (position < unformattedKey.Length)
        {
            result.Append(unformattedKey.AsSpan(position));
        }

        return result.ToString().ToLowerInvariant();
    }

    /// <summary>URI <c>otpauth://</c>. No debe ir a un log, a la URL ni a un atributo HTML (RS-08).</summary>
    public static string AuthenticatorUri(string email, string unformattedKey)
    {
        return string.Format(
            CultureInfo.InvariantCulture,
            "otpauth://totp/{0}:{1}?secret={2}&issuer={0}&digits=6",
            UrlEncoder.Default.Encode(Issuer),
            UrlEncoder.Default.Encode(email),
            unformattedKey);
    }

    /// <summary>SVG del QR. El texto de la URI no queda en el marcado: solo los módulos.</summary>
    public static string Svg(string authenticatorUri)
    {
        var qr = QrCode.EncodeText(authenticatorUri, QrCode.Ecc.Medium);
        return qr.ToSvgString(border: 4);
    }
}
