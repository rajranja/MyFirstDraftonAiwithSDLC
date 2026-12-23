using System.Text.Json;

namespace SampleApp.Core.FraudRules;

internal static class RuleParameterParser
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static T Parse<T>(string ruleCode, string json) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options)
                ?? throw new InvalidRuleParametersException(ruleCode, "parameters are empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidRuleParametersException(ruleCode, "parameters are not valid JSON for this rule type.", ex);
        }
    }
}
