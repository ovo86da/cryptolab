// Números de cuenta no secuenciales (RF-24, T13). No son un secreto (RS-50).
using CryptoLab.Api;

namespace CryptoLab.Tests.Api;

public class AccountNumberTests
{
    [Fact]
    public void Create_ManyNumbers_AreTenDigitsAndNotACounter()
    {
        // RF-24: un contador dejaría 0000000001, 0000000002, … Treinta seguidos no pueden
        // ser esa sucesión. El número no autoriza a leer la cuenta (RS-50).
        var numbers = Enumerable.Range(0, 30).Select(_ => AccountNumbers.Create()).ToArray();

        Assert.All(numbers, number =>
        {
            Assert.Equal(AccountNumbers.DigitCount, number.Length);
            Assert.Matches("^[0-9]{10}$", number);
        });

        var ordered = numbers.Select(ulong.Parse).Distinct().Order().ToArray();
        Assert.True(ordered.Length > 1);
        var counter = true;
        for (var i = 1; i < ordered.Length; i++)
        {
            if (ordered[i] != ordered[0] + (ulong)i)
            {
                counter = false;
                break;
            }
        }

        Assert.False(counter);
    }
}
