using System.Globalization;
using SampleApp.Core.Domain;

namespace SampleApp.Core.FraudRules;

/// <summary>
/// Pure rule engine. Callers supply the account's recent history (excluding the transaction being analysed).
/// </summary>
public sealed class FraudAnalyzer
{
    public AnalysisResult Analyze(
        TransactionInput transaction,
        IReadOnlyList<TransactionInput> history,
        IReadOnlyList<RuleDefinition> rules,
        RiskThresholds thresholds)
    {
        var flags = new List<RuleFlag>();
        foreach (var rule in rules.Where(r => r.IsEnabled))
        {
            var reason = rule.Type switch
            {
                FraudRuleType.LargeAmount => CheckLargeAmount(rule, transaction),
                FraudRuleType.RepeatedTransaction => CheckRepeated(rule, transaction, history),
                FraudRuleType.SuspiciousPattern => CheckPattern(rule, transaction, history),
                FraudRuleType.UnusualLocation => CheckLocation(rule, transaction, history),
                _ => null,
            };
            if (reason is not null)
            {
                flags.Add(new RuleFlag(rule.Code, reason, rule.Weight));
            }
        }

        if (flags.Count == 0)
        {
            return new AnalysisResult(0, null, flags);
        }

        var score = flags.Sum(f => f.Points);
        var level = score >= thresholds.HighAtOrAbove ? RiskLevel.High
            : score >= thresholds.MediumAtOrAbove ? RiskLevel.Medium
            : RiskLevel.Low;
        return new AnalysisResult(score, level, flags);
    }

    private static string? CheckLargeAmount(RuleDefinition rule, TransactionInput tx)
    {
        var p = RuleParameterParser.Parse<LargeAmountParameters>(rule.Code, rule.ParametersJson);
        return tx.AmountMinor >= p.ThresholdMinor
            ? $"Amount {Money(tx.AmountMinor)} is at or above the large-amount threshold {Money(p.ThresholdMinor)}."
            : null;
    }

    private static string? CheckRepeated(RuleDefinition rule, TransactionInput tx, IReadOnlyList<TransactionInput> history)
    {
        var p = RuleParameterParser.Parse<RepeatedTransactionParameters>(rule.Code, rule.ParametersJson);
        var window = TimeSpan.FromMinutes(p.WindowMinutes);
        var matches = 1 + history.Count(h =>
            h.AmountMinor == tx.AmountMinor
            && string.Equals(h.CounterpartyName, tx.CounterpartyName, StringComparison.OrdinalIgnoreCase)
            && (tx.TransactionUtc - h.TransactionUtc).Duration() <= window);
        return matches >= p.MinCount
            ? $"{matches} identical transactions within {p.WindowMinutes} minutes (limit {p.MinCount})."
            : null;
    }

    private static string? CheckPattern(RuleDefinition rule, TransactionInput tx, IReadOnlyList<TransactionInput> history)
    {
        var p = RuleParameterParser.Parse<SuspiciousPatternParameters>(rule.Code, rule.ParametersJson);
        var lower = p.ThresholdMinor * p.LowerPercent / 100;

        bool InBand(long amount) => amount >= lower && amount < p.ThresholdMinor;

        if (!InBand(tx.AmountMinor))
        {
            return null;
        }

        var window = TimeSpan.FromHours(p.WindowHours);
        var count = 1 + history.Count(h => InBand(h.AmountMinor) && (tx.TransactionUtc - h.TransactionUtc).Duration() <= window);
        return count >= p.MinCount
            ? $"{count} amounts just below {Money(p.ThresholdMinor)} within {p.WindowHours} hours."
            : null;
    }

    private static string? CheckLocation(RuleDefinition rule, TransactionInput tx, IReadOnlyList<TransactionInput> history)
    {
        var p = RuleParameterParser.Parse<UnusualLocationParameters>(rule.Code, rule.ParametersJson);
        if (p.HighRiskLocations.Any(l => string.Equals(l, tx.Location, StringComparison.OrdinalIgnoreCase)))
        {
            return $"Location '{tx.Location}' is on the high-risk list.";
        }

        if (history.Count < p.MinHistory)
        {
            return null;
        }

        var usual = history
            .GroupBy(h => h.Location, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .First().Key;
        return string.Equals(usual, tx.Location, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"Location '{tx.Location}' differs from the account's usual location '{usual}'.";
    }

    private static string Money(long minor) => (minor / 100m).ToString("N2", CultureInfo.InvariantCulture);
}
