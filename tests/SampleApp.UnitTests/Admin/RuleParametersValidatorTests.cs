using FluentAssertions;
using SampleApp.Core.Admin;
using SampleApp.Core.Domain;

namespace SampleApp.UnitTests.Admin;

public sealed class RuleParametersValidatorTests
{
    [Theory]
    [InlineData(FraudRuleType.LargeAmount, """{"thresholdMinor":1000000}""")]
    [InlineData(FraudRuleType.RepeatedTransaction, """{"minCount":3,"windowMinutes":10}""")]
    [InlineData(FraudRuleType.SuspiciousPattern, """{"thresholdMinor":1000000,"lowerPercent":90,"minCount":3,"windowHours":24}""")]
    [InlineData(FraudRuleType.UnusualLocation, """{"highRiskLocations":["XX-OFFSHORE","KP-PYO"],"minHistory":3}""")]
    public void Validate_ValidParameters_HasNoErrors(FraudRuleType type, string json)
    {
        var result = RuleParametersValidator.Validate(type, json);

        result.Errors.Should().BeEmpty();
        result.NormalisedJson.Should().NotBeNull();
    }

    [Fact]
    public void Validate_ValidParametersWithSpacesAndOddOrder_NormalisesToCompactJson()
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.RepeatedTransaction, """ { "windowMinutes" : 10, "minCount" : 3 } """);

        result.NormalisedJson.Should().Be("""{"minCount":3,"windowMinutes":10}""");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_Blank_IsRequired(string json)
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.LargeAmount, json);

        result.Errors.Should().ContainSingle().Which.Should().Be("Enter the parameters as JSON.");
        result.NormalisedJson.Should().BeNull();
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("[1,2]")]
    [InlineData("42")]
    [InlineData("null")]
    public void Validate_NotAJsonObject_IsRejected(string json)
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.LargeAmount, json);

        result.Errors.Should().ContainSingle().Which.Should().Be("Parameters must be a valid JSON object.");
    }

    [Fact]
    public void Validate_MissingProperty_IsFlagged()
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.RepeatedTransaction, """{"minCount":3}""");

        result.Errors.Should().ContainSingle().Which.Should().Be("Missing parameter 'windowMinutes'.");
    }

    [Fact]
    public void Validate_UnknownProperty_IsFlagged()
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.LargeAmount, """{"thresholdMinor":5,"extra":1}""");

        result.Errors.Should().ContainSingle().Which.Should().Be("Unknown parameter 'extra'.");
    }

    [Fact]
    public void Validate_WrongCasing_IsTreatedAsUnknownAndMissing()
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.LargeAmount, """{"ThresholdMinor":5}""");

        result.Errors.Should().Contain("Unknown parameter 'ThresholdMinor'.").And.Contain("Missing parameter 'thresholdMinor'.");
    }

    [Fact]
    public void Validate_DuplicateProperty_IsRejected()
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.LargeAmount, """{"thresholdMinor":5,"thresholdMinor":6}""");

        result.Errors.Should().Contain("Parameter 'thresholdMinor' appears more than once.");
    }

    [Theory]
    [InlineData("""{"thresholdMinor":0}""")]
    [InlineData("""{"thresholdMinor":-5}""")]
    public void Validate_LargeAmountThresholdNotPositive_IsRejected(string json)
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.LargeAmount, json);

        result.Errors.Should().ContainSingle().Which.Should().Be("thresholdMinor must be a whole number between 1 and 9,000,000,000,000.");
    }

    [Theory]
    [InlineData("""{"thresholdMinor":"100"}""")]
    [InlineData("""{"thresholdMinor":10.5}""")]
    [InlineData("""{"thresholdMinor":true}""")]
    [InlineData("""{"thresholdMinor":null}""")]
    [InlineData("""{"thresholdMinor":1e3}""")]
    public void Validate_NonIntegerNumber_IsRejected(string json)
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.LargeAmount, json);

        result.Errors.Should().ContainSingle().Which.Should().StartWith("thresholdMinor must be a whole number");
    }

    [Theory]
    [InlineData("""{"minCount":1,"windowMinutes":10}""", "minCount must be a whole number between 2 and 1,000.")]
    [InlineData("""{"minCount":1001,"windowMinutes":10}""", "minCount must be a whole number between 2 and 1,000.")]
    [InlineData("""{"minCount":3,"windowMinutes":0}""", "windowMinutes must be a whole number between 1 and 10,080.")]
    [InlineData("""{"minCount":3,"windowMinutes":10081}""", "windowMinutes must be a whole number between 1 and 10,080.")]
    public void Validate_RepeatedTransactionOutOfRange_IsRejected(string json, string expected)
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.RepeatedTransaction, json);

        result.Errors.Should().ContainSingle().Which.Should().Be(expected);
    }

    [Theory]
    [InlineData("""{"thresholdMinor":0,"lowerPercent":90,"minCount":3,"windowHours":24}""", "thresholdMinor")]
    [InlineData("""{"thresholdMinor":5,"lowerPercent":0,"minCount":3,"windowHours":24}""", "lowerPercent")]
    [InlineData("""{"thresholdMinor":5,"lowerPercent":100,"minCount":3,"windowHours":24}""", "lowerPercent")]
    [InlineData("""{"thresholdMinor":5,"lowerPercent":90,"minCount":1,"windowHours":24}""", "minCount")]
    [InlineData("""{"thresholdMinor":5,"lowerPercent":90,"minCount":3,"windowHours":721}""", "windowHours")]
    public void Validate_SuspiciousPatternOutOfRange_NamesTheField(string json, string field)
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.SuspiciousPattern, json);

        result.Errors.Should().ContainSingle().Which.Should().StartWith(field + " must be a whole number");
    }

    [Fact]
    public void Validate_UnusualLocationEmptyListAndZeroHistory_IsAllowed()
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.UnusualLocation, """{"highRiskLocations":[],"minHistory":0}""");

        result.Errors.Should().BeEmpty();
    }

    [Theory]
    [InlineData("""{"highRiskLocations":"XX","minHistory":3}""")]
    [InlineData("""{"highRiskLocations":[1,2],"minHistory":3}""")]
    [InlineData("""{"highRiskLocations":["ok",""],"minHistory":3}""")]
    [InlineData("""{"highRiskLocations":["  "],"minHistory":3}""")]
    public void Validate_UnusualLocationBadList_IsRejected(string json)
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.UnusualLocation, json);

        result.Errors.Should().ContainSingle().Which.Should().StartWith("highRiskLocations must be a list of");
    }

    [Fact]
    public void Validate_UnusualLocationTooLongEntry_IsRejected()
    {
        var json = $$"""{"highRiskLocations":["{{new string('x', 101)}}"],"minHistory":3}""";

        var result = RuleParametersValidator.Validate(FraudRuleType.UnusualLocation, json);

        result.Errors.Should().ContainSingle().Which.Should().Contain("100 characters");
    }

    [Fact]
    public void Validate_UnusualLocationTooManyEntries_IsRejected()
    {
        var items = string.Join(",", Enumerable.Range(0, 201).Select(i => $"\"L{i}\""));

        var result = RuleParametersValidator.Validate(FraudRuleType.UnusualLocation, $$"""{"highRiskLocations":[{{items}}],"minHistory":3}""");

        result.Errors.Should().ContainSingle().Which.Should().Contain("200");
    }

    [Fact]
    public void Validate_UnusualLocation_TrimsEntriesAndNormalises()
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.UnusualLocation, """{"minHistory":3,"highRiskLocations":[" XX-A "," YY-B"]}""");

        result.NormalisedJson.Should().Be("""{"highRiskLocations":["XX-A","YY-B"],"minHistory":3}""");
    }

    [Fact]
    public void Validate_UnusualLocationMinHistoryOutOfRange_IsRejected()
    {
        var result = RuleParametersValidator.Validate(FraudRuleType.UnusualLocation, """{"highRiskLocations":[],"minHistory":1001}""");

        result.Errors.Should().ContainSingle().Which.Should().Be("minHistory must be a whole number between 0 and 1,000.");
    }

    [Fact]
    public void Validate_TooLong_IsRejected()
    {
        var items = string.Join(",", Enumerable.Range(0, 200).Select(i => $"\"LOCATION-NUMBER-{i:D3}\""));

        var result = RuleParametersValidator.Validate(FraudRuleType.UnusualLocation, $$"""{"highRiskLocations":[{{items}}],"minHistory":3}""");

        result.Errors.Should().ContainSingle().Which.Should().Contain("4,000 characters");
    }

    [Fact]
    public void Validate_UndefinedType_IsRejected()
    {
        var result = RuleParametersValidator.Validate((FraudRuleType)99, "{}");

        result.Errors.Should().ContainSingle().Which.Should().Be("Choose a rule type.");
    }

    [Theory]
    [InlineData("LARGE_AMOUNT", true)]
    [InlineData("A1", true)]
    [InlineData("A", false)]
    [InlineData("lower", false)]
    [InlineData("HAS SPACE", false)]
    [InlineData("HAS-DASH", false)]
    [InlineData("", false)]
    public void IsValidCode_Checks_UppercaseDigitsUnderscore(string code, bool expected)
    {
        RuleParametersValidator.IsValidCode(code).Should().Be(expected);
    }

    [Fact]
    public void IsValidCode_TrailingNewline_IsRejected()
    {
        RuleParametersValidator.IsValidCode("AB\n").Should().BeFalse();
    }

    [Fact]
    public void IsValidCode_Over50Characters_IsRejected()
    {
        RuleParametersValidator.IsValidCode(new string('A', 51)).Should().BeFalse();
        RuleParametersValidator.IsValidCode(new string('A', 50)).Should().BeTrue();
    }
}
