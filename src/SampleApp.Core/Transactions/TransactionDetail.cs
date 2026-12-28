using SampleApp.Core.Domain;

namespace SampleApp.Core.Transactions;

public sealed record FlagDetail(string RuleName, string Reason, int Points);

public sealed record InvestigationSummary(int Id, InvestigationStatus Status);

public sealed record TransactionDetail(
    int Id,
    string AccountId,
    string? CounterpartyName,
    string? ExternalRef,
    string Category,
    long AmountMinor,
    string Currency,
    DateTime TransactionUtc,
    string Location,
    string Channel,
    TransactionSource Source,
    string CreatedBy,
    DateTime CreatedUtc,
    int RiskScore,
    RiskLevel? RiskLevel,
    IReadOnlyList<FlagDetail> Flags,
    InvestigationSummary? Investigation);
