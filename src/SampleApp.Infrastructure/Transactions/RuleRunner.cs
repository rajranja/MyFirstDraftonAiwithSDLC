using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SampleApp.Core.Domain;
using SampleApp.Core.FraudRules;
using SampleApp.Infrastructure.Data;

namespace SampleApp.Infrastructure.Transactions;

/// <summary>The rules and thresholds in force for one analysis run, loaded once so an import does not re-read them per row.</summary>
public sealed record RuleSet(
    IReadOnlyList<RuleDefinition> Definitions,
    IReadOnlyDictionary<string, int> RuleIdsByCode,
    RiskThresholds Thresholds);

/// <summary>Loads rules, settings and account history, runs the pure <see cref="FraudAnalyzer"/>, and applies the result to an entity.</summary>
public sealed class RuleRunner
{
    private const int HistoryLimit = 200;
    private const int DefaultMediumThreshold = 30;
    private const int DefaultHighThreshold = 60;

    private readonly AppDbContext _db;
    private readonly FraudAnalyzer _analyzer;

    public RuleRunner(AppDbContext db, FraudAnalyzer analyzer)
    {
        _db = db;
        _analyzer = analyzer;
    }

    public async Task<RuleSet> LoadRuleSetAsync(CancellationToken cancellationToken)
    {
        var rules = await _db.FraudRules.AsNoTracking().ToListAsync(cancellationToken);
        var settings = await _db.Settings.AsNoTracking()
            .Where(s => s.Key == SettingKeys.RiskMediumThreshold || s.Key == SettingKeys.RiskHighThreshold)
            .ToDictionaryAsync(s => s.Key, s => s.Value, cancellationToken);

        return new RuleSet(
            rules.Select(r => new RuleDefinition(r.Code, r.Type, r.IsEnabled, r.Weight, r.ParametersJson)).ToList(),
            rules.ToDictionary(r => r.Code, r => r.Id, StringComparer.Ordinal),
            new RiskThresholds(
                ParseSetting(settings, SettingKeys.RiskMediumThreshold, DefaultMediumThreshold),
                ParseSetting(settings, SettingKeys.RiskHighThreshold, DefaultHighThreshold)));
    }

    /// <summary>The account's most recent transactions (excluding <paramref name="excludeId"/>), newest first.</summary>
    public async Task<List<TransactionInput>> LoadHistoryAsync(string accountId, int? excludeId, CancellationToken cancellationToken) =>
        await _db.Transactions.AsNoTracking()
            .Where(t => t.AccountId == accountId && (excludeId == null || t.Id != excludeId))
            .OrderByDescending(t => t.TransactionUtc)
            .Take(HistoryLimit)
            .Select(t => new TransactionInput(t.AccountId, t.CounterpartyName, t.AmountMinor, t.TransactionUtc, t.Location, t.Channel))
            .ToListAsync(cancellationToken);

    public static TransactionInput ToInput(Transaction t) =>
        new(t.AccountId, t.CounterpartyName, t.AmountMinor, t.TransactionUtc, t.Location, t.Channel);

    public AnalysisResult Analyze(Transaction entity, IReadOnlyList<TransactionInput> history, RuleSet ruleSet) =>
        _analyzer.Analyze(ToInput(entity), history, ruleSet.Definitions, ruleSet.Thresholds);

    /// <summary>Adds the flags and creates or updates the investigation on the (tracked or new) transaction.</summary>
    public static void Apply(Transaction entity, AnalysisResult result, RuleSet ruleSet, DateTime now)
    {
        foreach (var flag in result.Flags)
        {
            entity.Flags.Add(new TransactionFlag { FraudRuleId = ruleSet.RuleIdsByCode[flag.RuleCode], Reason = flag.Reason, Points = flag.Points });
        }

        if (result.Level is { } level)
        {
            entity.Investigation ??= new Investigation { Status = InvestigationStatus.New };
            entity.Investigation.RiskScore = result.Score;
            entity.Investigation.RiskLevel = level;
            entity.Investigation.UpdatedUtc = now;
        }
        else if (entity.Investigation is not null)
        {
            // Clean now, but keep the investigation: it may hold notes and status history (audit trail).
            entity.Investigation.RiskScore = 0;
            entity.Investigation.RiskLevel = RiskLevel.Low;
            entity.Investigation.UpdatedUtc = now;
        }
    }

    private static int ParseSetting(Dictionary<string, string> source, string key, int fallback) =>
        source.TryGetValue(key, out var raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
}
