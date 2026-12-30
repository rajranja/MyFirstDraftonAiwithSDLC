using SampleApp.Core.Domain;

namespace SampleApp.Core.Reports;

public enum TrendGranularity
{
    Day = 0,
    Week,
}

/// <summary>One bar of the trend: <see cref="Start"/> is the day, or the Monday of the week, that the counts cover.</summary>
public sealed record TrendPoint(DateOnly Start, int Total, int Flagged);

public sealed record RuleCount(string Code, string Name, int Count);

public sealed record AccountCount(string AccountId, int FlaggedCount);

/// <summary>
/// Dashboard figures for transactions dated <see cref="From"/> to <see cref="To"/> inclusive (UTC days).
/// A transaction is flagged when at least one rule flagged it; risk and status come from its investigation,
/// so <see cref="ByRisk"/> and <see cref="ByStatus"/> each add up to <see cref="FlaggedTransactions"/>.
/// </summary>
public sealed record DashboardData(
    DateOnly From,
    DateOnly To,
    int TotalTransactions,
    int FlaggedTransactions,
    IReadOnlyDictionary<RiskLevel, int> ByRisk,
    IReadOnlyDictionary<InvestigationStatus, int> ByStatus,
    TrendGranularity Granularity,
    IReadOnlyList<TrendPoint> Trend,
    IReadOnlyList<RuleCount> TopRules,
    IReadOnlyList<AccountCount> TopAccounts)
{
    /// <summary>Flagged share of all transactions in the range, one decimal place; 0 when there are none.</summary>
    public decimal FlaggedPercent =>
        TotalTransactions == 0 ? 0m : Math.Round(FlaggedTransactions * 100m / TotalTransactions, 1, MidpointRounding.AwayFromZero);
}

/// <summary>Filters shared by the suspicious-activity report and its CSV export. Null means "any".</summary>
public sealed record SuspiciousQuery(DateOnly? From, DateOnly? To, RiskLevel? Risk, InvestigationStatus? Status);

public sealed record SuspiciousRow(
    int TransactionId,
    DateTime TransactionUtc,
    string AccountId,
    string? Counterparty,
    string Category,
    long AmountMinor,
    string Currency,
    string Location,
    string Channel,
    int RiskScore,
    RiskLevel RiskLevel,
    InvestigationStatus Status,
    string Rules);

/// <summary>Rows for export. <see cref="Truncated"/> is true when more rows matched than the export limit.</summary>
public sealed record SuspiciousExport(IReadOnlyList<SuspiciousRow> Rows, bool Truncated);
