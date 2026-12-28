using FluentAssertions;
using SampleApp.Core.Admin;
using SampleApp.Core.Domain;

namespace SampleApp.UnitTests.Admin;

public class SettingsValidatorTests
{
    private static Dictionary<string, string> Valid() => new()
    {
        [SettingKeys.RiskMediumThreshold] = "30",
        [SettingKeys.RiskHighThreshold] = "60",
        [SettingKeys.UploadMaxFileSizeMb] = "5",
        [SettingKeys.UploadMaxRows] = "5000",
        [SettingKeys.DashboardDefaultRangeDays] = "30",
    };

    private static IReadOnlyDictionary<string, string> Validate(Action<Dictionary<string, string>> change)
    {
        var values = Valid();
        change(values);
        return SettingsValidator.Validate(values);
    }

    [Fact]
    public void Validate_TheSeededDefaults_AreValid()
    {
        SettingsValidator.Validate(Valid()).Should().BeEmpty();
    }

    [Theory]
    [InlineData(SettingKeys.RiskMediumThreshold, "1")]
    [InlineData(SettingKeys.RiskMediumThreshold, "59")]
    [InlineData(SettingKeys.RiskHighThreshold, "1000")]
    [InlineData(SettingKeys.UploadMaxFileSizeMb, "1")]
    [InlineData(SettingKeys.UploadMaxFileSizeMb, "50")]
    [InlineData(SettingKeys.UploadMaxRows, "1")]
    [InlineData(SettingKeys.UploadMaxRows, "50000")]
    [InlineData(SettingKeys.DashboardDefaultRangeDays, "1")]
    [InlineData(SettingKeys.DashboardDefaultRangeDays, "365")]
    [InlineData(SettingKeys.UploadMaxRows, " 100 ")]
    public void Validate_ValuesOnTheBoundaries_AreValid(string key, string value)
    {
        Validate(v => v[key] = value).Should().BeEmpty();
    }

    [Theory]
    [InlineData(SettingKeys.RiskMediumThreshold, "0")]
    [InlineData(SettingKeys.RiskMediumThreshold, "-5")]
    [InlineData(SettingKeys.RiskHighThreshold, "1001")]
    [InlineData(SettingKeys.UploadMaxFileSizeMb, "51")]
    [InlineData(SettingKeys.UploadMaxRows, "50001")]
    [InlineData(SettingKeys.DashboardDefaultRangeDays, "366")]
    [InlineData(SettingKeys.DashboardDefaultRangeDays, "abc")]
    [InlineData(SettingKeys.DashboardDefaultRangeDays, "3.5")]
    [InlineData(SettingKeys.UploadMaxRows, "99999999999999")]
    [InlineData(SettingKeys.UploadMaxRows, "1,000")]
    public void Validate_OutOfRangeOrNotAWholeNumber_NamesTheSetting(string key, string value)
    {
        var errors = Validate(v => v[key] = value);

        errors.Should().ContainKey(key);
        errors[key].Should().Contain(SettingsValidator.Label(key)).And.Contain("whole number between");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_BlankValue_IsRequired(string value)
    {
        var errors = Validate(v => v[SettingKeys.UploadMaxRows] = value);

        errors[SettingKeys.UploadMaxRows].Should().Contain("is required");
    }

    [Fact]
    public void Validate_MissingKey_IsRequired()
    {
        var errors = Validate(v => v.Remove(SettingKeys.DashboardDefaultRangeDays));

        errors[SettingKeys.DashboardDefaultRangeDays].Should().Contain("is required");
    }

    [Theory]
    [InlineData("60", "60")]
    [InlineData("70", "60")]
    public void Validate_MediumNotBelowHigh_ErrorsOnTheHighThreshold(string medium, string high)
    {
        var errors = Validate(v =>
        {
            v[SettingKeys.RiskMediumThreshold] = medium;
            v[SettingKeys.RiskHighThreshold] = high;
        });

        errors.Should().ContainSingle().Which.Key.Should().Be(SettingKeys.RiskHighThreshold);
        errors[SettingKeys.RiskHighThreshold].Should().Contain("greater than the medium");
    }

    [Fact]
    public void Validate_MediumJustBelowHigh_IsValid()
    {
        Validate(v =>
        {
            v[SettingKeys.RiskMediumThreshold] = "59";
            v[SettingKeys.RiskHighThreshold] = "60";
        }).Should().BeEmpty();
    }

    [Fact]
    public void Validate_UnknownKey_IsReported()
    {
        var errors = Validate(v => v["Evil.Setting"] = "1");

        errors["Evil.Setting"].Should().Contain("not recognised");
    }

    [Theory]
    [InlineData(" 007 ", "7")]
    [InlineData("30", "30")]
    public void Normalise_StripsPaddingAndLeadingZeros(string input, string expected)
    {
        SettingsValidator.Normalise(input).Should().Be(expected);
    }
}
