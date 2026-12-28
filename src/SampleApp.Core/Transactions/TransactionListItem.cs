using SampleApp.Core.Domain;

namespace SampleApp.Core.Transactions;

public sealed record TransactionListItem(
    int Id,
    string AccountId,
    string? CounterpartyName,
    string Category,
    long AmountMinor,
    string Currency,
    DateTime TransactionUtc,
    string Location,
    RiskLevel? RiskLevel,
    int? RiskScore,
    int FlagCount);
