using SampleApp.Core.Domain;

namespace SampleApp.Core.FraudRules;

public sealed record AnalysisResult(int Score, RiskLevel? Level, IReadOnlyList<RuleFlag> Flags)
{
    public bool IsClean => Flags.Count == 0;
}
