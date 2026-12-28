using FluentAssertions;
using SampleApp.Core.Transactions;

namespace SampleApp.UnitTests.Transactions;

public class AccountMaskTests
{
    [Theory]
    [InlineData("ACC-1234567890", "****7890")]
    [InlineData("12345", "****2345")]
    [InlineData("1234", "****")]
    [InlineData("", "****")]
    [InlineData(null, "****")]
    public void Mask_KeepsOnlyTheLastFourCharacters(string? input, string expected)
    {
        AccountMask.Mask(input).Should().Be(expected);
    }
}
