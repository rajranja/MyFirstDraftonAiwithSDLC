using SampleApp.Core.Domain;

namespace SampleApp.Core.Investigations;

public sealed record InvestigationListItem(
    int Id,
    int TransactionId,
    string AccountId,
    long AmountMinor,
    string Currency,
    DateTime TransactionUtc,
    RiskLevel? RiskLevel,
    int RiskScore,
    InvestigationStatus Status,
    string? AssignedTo,
    int FlagCount,
    int NoteCount,
    DateTime UpdatedUtc);
