using System.Globalization;
using SampleApp.Core.Domain;

namespace SampleApp.Core.Admin;

/// <summary>Pure validation of the editable system settings (AC-M4).</summary>
public static class SettingsValidator
{
    private sealed record Rule(string Label, int Min, int Max);

    private static readonly IReadOnlyDictionary<string, Rule> Rules = new Dictionary<string, Rule>(StringComparer.Ordinal)
    {
        [SettingKeys.RiskMediumThreshold] = new("Medium risk threshold", 1, 1_000),
        [SettingKeys.RiskHighThreshold] = new("High risk threshold", 1, 1_000),
        [SettingKeys.UploadMaxFileSizeMb] = new("Maximum upload size (MB)", 1, 50),
        [SettingKeys.UploadMaxRows] = new("Maximum rows per upload", 1, 50_000),
        [SettingKeys.DashboardDefaultRangeDays] = new("Default dashboard range (days)", 1, 365),
    };

    public static IReadOnlyCollection<string> Keys => Rules.Keys.ToList();

    public static string Label(string key) => Rules.TryGetValue(key, out var rule) ? rule.Label : key;

    /// <summary>
    /// Validates a complete set of values (every key in <see cref="Keys"/> should be present).
    /// Returns an error message per offending key; empty when valid.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Validate(IReadOnlyDictionary<string, string> values)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var key in values.Keys.Where(k => !Rules.ContainsKey(k)))
        {
            errors[key] = "This setting is not recognised.";
        }

        foreach (var (key, rule) in Rules)
        {
            if (!values.TryGetValue(key, out var raw))
            {
                errors[key] = $"{rule.Label} is required.";
                continue;
            }

            var text = raw?.Trim() ?? string.Empty;
            if (text.Length == 0)
            {
                errors[key] = $"{rule.Label} is required.";
            }
            else if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < rule.Min || number > rule.Max)
            {
                errors[key] = $"{rule.Label} must be a whole number between {rule.Min.ToString("N0", CultureInfo.InvariantCulture)} and {rule.Max.ToString("N0", CultureInfo.InvariantCulture)}.";
            }
            else
            {
                numbers[key] = number;
            }
        }

        if (numbers.TryGetValue(SettingKeys.RiskMediumThreshold, out var medium)
            && numbers.TryGetValue(SettingKeys.RiskHighThreshold, out var high)
            && medium >= high)
        {
            errors[SettingKeys.RiskHighThreshold] = "The high risk threshold must be greater than the medium risk threshold.";
        }

        return errors;
    }

    /// <summary>The canonical stored form of a validated value (no padding, no leading zeros).</summary>
    public static string Normalise(string value) =>
        int.Parse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
}
