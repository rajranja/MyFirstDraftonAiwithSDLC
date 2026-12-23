namespace SampleApp.Core.FraudRules;

public sealed class InvalidRuleParametersException : Exception
{
    public InvalidRuleParametersException(string ruleCode, string message, Exception? inner = null)
        : base($"Rule '{ruleCode}': {message}", inner)
    {
        RuleCode = ruleCode;
    }

    public string RuleCode { get; }
}
