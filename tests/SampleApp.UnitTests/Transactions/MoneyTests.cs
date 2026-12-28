using System.Globalization;
using FluentAssertions;
using SampleApp.Core.Transactions;

namespace SampleApp.UnitTests.Transactions;

public class MoneyTests
{
    [Theory]
    [InlineData("0.01", 1)]
    [InlineData("10", 1000)]
    [InlineData("10000.00", 1000000)]
    [InlineData("1234.56", 123456)]
    public void TryToMinor_AmountWithAtMostTwoDecimals_ReturnsMinorUnits(string amount, long expected)
    {
        Money.TryToMinor(decimal.Parse(amount, CultureInfo.InvariantCulture), out var minor).Should().BeTrue();

        minor.Should().Be(expected);
    }

    [Theory]
    [InlineData("0.001")]
    [InlineData("10.005")]
    [InlineData("79228162514264337593543950335")]
    public void TryToMinor_MoreThanTwoDecimalsOrOverflow_ReturnsFalse(string amount)
    {
        Money.TryToMinor(decimal.Parse(amount, CultureInfo.InvariantCulture), out _).Should().BeFalse();
    }

    [Fact]
    public void Format_MinorUnits_ShowsTwoDecimalsWithGrouping()
    {
        Money.Format(123456789).Should().Be("1,234,567.89");
    }
}
