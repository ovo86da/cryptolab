// Textos de las cuentas en pantalla (T18d): número enmascarado y monto con signo.
using CryptoLab.Web;

namespace CryptoLab.Tests.Web;

public class BankTextTests
{
    [Fact]
    public void MaskedNumber_ValidNumber_ShowsOnlyLastFour()
    {
        Assert.Equal("•••• 3746", BankText.MaskedNumber("4819203746"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("48192037<b>")]
    public void MaskedNumber_ValueOutsideTheContract_ShowsADash(string? number)
    {
        // Un número que no cumple el contrato (diez dígitos) no se copia a la pantalla,
        // ni siquiera en parte: podría traer marcado o texto de otra persona.
        Assert.Equal("—", BankText.MaskedNumber(number));
    }

    [Theory]
    [InlineData("debit", 5_000, "− USD 50,00")]
    [InlineData("credit", 123_456, "+ USD 1.234,56")]
    [InlineData("otro", 5_000, "USD 50,00")]
    public void SignedAmount_ByKind_PutsTheSign(string kind, long cents, string expected)
    {
        Assert.Equal(expected, BankText.SignedAmount(kind, cents));
    }
}
