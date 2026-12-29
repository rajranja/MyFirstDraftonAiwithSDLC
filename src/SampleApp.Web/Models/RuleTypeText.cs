using SampleApp.Core.Domain;

namespace SampleApp.Web.Models;

public static class RuleTypeText
{
    public static string Label(FraudRuleType type) => type switch
    {
        FraudRuleType.LargeAmount => "Large amount",
        FraudRuleType.RepeatedTransaction => "Repeated transaction",
        FraudRuleType.SuspiciousPattern => "Suspicious pattern",
        FraudRuleType.UnusualLocation => "Unusual location",
        _ => type.ToString(),
    };
}
