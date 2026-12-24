namespace SampleApp.Core.Domain;

public sealed class FraudRule
{
    public int Id { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public FraudRuleType Type { get; set; }

    /// <summary>JSON validated per rule type by the rule engine.</summary>
    public string ParametersJson { get; set; } = "{}";

    public int Weight { get; set; }

    public bool IsEnabled { get; set; } = true;
}
