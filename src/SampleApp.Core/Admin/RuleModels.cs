using SampleApp.Core.Domain;

namespace SampleApp.Core.Admin;

/// <summary>Everything an admin supplies when creating a rule. Code and type are fixed once created.</summary>
public sealed record RuleCreateInput(string Code, string Name, string Description, FraudRuleType Type, string ParametersJson, int Weight, bool IsEnabled);

/// <summary>What an admin may change on an existing rule.</summary>
public sealed record RuleUpdateInput(string Name, string Description, string ParametersJson, int Weight, bool IsEnabled);

public sealed record RuleListItem(
    int Id,
    string Code,
    string Name,
    string Description,
    FraudRuleType Type,
    string ParametersJson,
    int Weight,
    bool IsEnabled,
    int FlagCount);
