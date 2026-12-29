using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SampleApp.Core.Domain;

namespace SampleApp.Core.Admin;

/// <summary>Result of validating a rule's parameter JSON. <see cref="NormalisedJson"/> is set only when there are no errors.</summary>
public sealed record RuleParametersResult(IReadOnlyList<string> Errors, string? NormalisedJson);

/// <summary>
/// Strict, pure validation of the parameter JSON for each rule type: exact camelCase property names,
/// no unknown or missing properties, whole numbers within fixed ranges. Mirrors the records the rule engine reads.
/// </summary>
public static class RuleParametersValidator
{
    public const int MaxJsonLength = 4000;
    public const int MaxLocations = 200;
    public const int MaxLocationLength = 100;
    public const int MaxCodeLength = 50;
    public const long MaxAmountMinor = 9_000_000_000_000;

    private const int MaxRawLength = 16_000;

    private static readonly Regex CodePattern = new("^[A-Z0-9_]{2,50}\\z", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private sealed record NumberSpec(string Name, long Min, long Max);

    private static readonly NumberSpec[] LargeAmount = [new("thresholdMinor", 1, MaxAmountMinor)];

    private static readonly NumberSpec[] Repeated = [new("minCount", 2, 1000), new("windowMinutes", 1, 10080)];

    private static readonly NumberSpec[] Pattern =
    [
        new("thresholdMinor", 1, MaxAmountMinor),
        new("lowerPercent", 1, 99),
        new("minCount", 2, 1000),
        new("windowHours", 1, 720),
    ];

    private const string LocationsName = "highRiskLocations";
    private static readonly NumberSpec MinHistory = new("minHistory", 0, 1000);

    public static bool IsValidCode(string? code) => code is not null && CodePattern.IsMatch(code);

    public static RuleParametersResult Validate(FraudRuleType type, string? json)
    {
        if (!Enum.IsDefined(type))
        {
            return Fail("Choose a rule type.");
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            return Fail("Enter the parameters as JSON.");
        }

        if (json.Length > MaxRawLength)
        {
            return Fail(TooLong);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        }
        catch (JsonException)
        {
            return Fail(NotObject);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Fail(NotObject);
            }

            var errors = new List<string>();
            var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!properties.TryAdd(property.Name, property.Value))
                {
                    errors.Add($"Parameter '{property.Name}' appears more than once.");
                }
            }

            var specs = type switch
            {
                FraudRuleType.LargeAmount => LargeAmount,
                FraudRuleType.RepeatedTransaction => Repeated,
                FraudRuleType.SuspiciousPattern => Pattern,
                _ => [MinHistory],
            };
            var known = specs.Select(s => s.Name).ToList();
            if (type == FraudRuleType.UnusualLocation)
            {
                known.Insert(0, LocationsName);
            }

            foreach (var name in properties.Keys.Where(k => !known.Contains(k)))
            {
                errors.Add($"Unknown parameter '{name}'.");
            }

            foreach (var name in known.Where(k => !properties.ContainsKey(k)))
            {
                errors.Add($"Missing parameter '{name}'.");
            }

            var numbers = new Dictionary<string, long>();
            foreach (var spec in specs.Where(s => properties.ContainsKey(s.Name)))
            {
                if (TryReadNumber(properties[spec.Name], spec, out var value))
                {
                    numbers[spec.Name] = value;
                }
                else
                {
                    errors.Add(NumberMessage(spec));
                }
            }

            string[]? locations = null;
            if (type == FraudRuleType.UnusualLocation && properties.TryGetValue(LocationsName, out var list))
            {
                locations = ReadLocations(list, errors);
            }

            if (errors.Count > 0)
            {
                return new RuleParametersResult(errors, null);
            }

            var normalised = Write(type, specs, numbers, locations);
            return normalised.Length > MaxJsonLength ? Fail(TooLong) : new RuleParametersResult([], normalised);
        }
    }

    private const string NotObject = "Parameters must be a valid JSON object.";
    private const string TooLong = "Parameters are too long (maximum 4,000 characters).";

    private static RuleParametersResult Fail(string message) => new([message], null);

    private static string NumberMessage(NumberSpec spec) =>
        string.Create(CultureInfo.InvariantCulture, $"{spec.Name} must be a whole number between {spec.Min:N0} and {spec.Max:N0}.");

    private static bool TryReadNumber(JsonElement element, NumberSpec spec, out long value)
    {
        value = 0;
        // GetRawText check rejects 1e3 and 10.0, which are valid JSON numbers but not whole-number literals.
        return element.ValueKind == JsonValueKind.Number
            && long.TryParse(element.GetRawText(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)
            && value >= spec.Min
            && value <= spec.Max;
    }

    private static string[]? ReadLocations(JsonElement element, List<string> errors)
    {
        var message = $"{LocationsName} must be a list of up to {MaxLocations} text values, each 1 to {MaxLocationLength} characters.";
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() > MaxLocations)
        {
            errors.Add(message);
            return null;
        }

        var result = new List<string>();
        foreach (var item in element.EnumerateArray())
        {
            var text = item.ValueKind == JsonValueKind.String ? item.GetString()?.Trim() : null;
            if (string.IsNullOrEmpty(text) || text.Length > MaxLocationLength)
            {
                errors.Add(message);
                return null;
            }

            result.Add(text);
        }

        return [.. result];
    }

    private static string Write(FraudRuleType type, NumberSpec[] specs, Dictionary<string, long> numbers, string[]? locations)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            if (type == FraudRuleType.UnusualLocation)
            {
                writer.WriteStartArray(LocationsName);
                foreach (var location in locations ?? [])
                {
                    writer.WriteStringValue(location);
                }

                writer.WriteEndArray();
            }

            foreach (var spec in specs)
            {
                writer.WriteNumber(spec.Name, numbers[spec.Name]);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
