using SampleApp.Core.Domain;

namespace SampleApp.Core.FraudRules;

public sealed record RuleDefinition(string Code, FraudRuleType Type, bool IsEnabled, int Weight, string ParametersJson);
