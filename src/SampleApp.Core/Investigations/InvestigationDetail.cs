using SampleApp.Core.Domain;
using SampleApp.Core.Transactions;

namespace SampleApp.Core.Investigations;

public sealed record NoteItem(int Id, string Author, string Text, DateTime CreatedUtc);

public sealed record StatusChangeItem(InvestigationStatus From, InvestigationStatus To, string ChangedBy, DateTime ChangedUtc);

public sealed record InvestigationDetail(
    int Id,
    int TransactionId,
    string AccountId,
    string? CounterpartyName,
    string Category,
    long AmountMinor,
    string Currency,
    DateTime TransactionUtc,
    string Location,
    string Channel,
    RiskLevel? RiskLevel,
    int RiskScore,
    InvestigationStatus Status,
    int? AssignedToUserId,
    string? AssignedTo,
    DateTime UpdatedUtc,
    IReadOnlyList<FlagDetail> Flags,
    IReadOnlyList<NoteItem> Notes,
    IReadOnlyList<StatusChangeItem> History);
