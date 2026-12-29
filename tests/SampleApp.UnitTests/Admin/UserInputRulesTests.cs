using FluentAssertions;
using SampleApp.Core.Admin;

namespace SampleApp.UnitTests.Admin;

public sealed class UserInputRulesTests
{
    [Theory]
    [InlineData("abc", true)]
    [InlineData("a.b_c-d9", true)]
    [InlineData("Alex.Admin", true)]
    [InlineData("ab", false)]
    [InlineData("has space", false)]
    [InlineData("semi;colon", false)]
    [InlineData("../etc", false)]
    [InlineData("é-user", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidUserName_Checks_AllowedCharactersAndLength(string? name, bool expected)
    {
        UserInputRules.IsValidUserName(name).Should().Be(expected);
    }

    [Fact]
    public void IsValidUserName_Boundary50_IsAllowedAnd51IsNot()
    {
        UserInputRules.IsValidUserName(new string('a', 50)).Should().BeTrue();
        UserInputRules.IsValidUserName(new string('a', 51)).Should().BeFalse();
    }

    [Fact]
    public void IsValidUserName_TrailingNewline_IsRejected()
    {
        UserInputRules.IsValidUserName("abc\n").Should().BeFalse();
    }

    [Theory]
    [InlineData("Alex Admin", true)]
    [InlineData("  ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidDisplayName_RequiresNonBlank(string? name, bool expected)
    {
        UserInputRules.IsValidDisplayName(name).Should().Be(expected);
    }

    [Fact]
    public void IsValidDisplayName_Boundary100_IsAllowedAnd101IsNot()
    {
        UserInputRules.IsValidDisplayName(new string('n', 100)).Should().BeTrue();
        UserInputRules.IsValidDisplayName(new string('n', 101)).Should().BeFalse();
    }

    [Theory]
    [InlineData("12345678", true)]
    [InlineData("1234567", false)]
    [InlineData("        ", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidPassword_Checks_Length(string? password, bool expected)
    {
        UserInputRules.IsValidPassword(password).Should().Be(expected);
    }

    [Fact]
    public void IsValidPassword_Boundary128_IsAllowedAnd129IsNot()
    {
        UserInputRules.IsValidPassword(new string('p', 128)).Should().BeTrue();
        UserInputRules.IsValidPassword(new string('p', 129)).Should().BeFalse();
    }
}
