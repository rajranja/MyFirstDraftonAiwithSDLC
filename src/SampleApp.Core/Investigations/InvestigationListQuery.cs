using SampleApp.Core.Domain;

namespace SampleApp.Core.Investigations;

public enum InvestigationSort
{
    RiskDesc = 0,
    UpdatedDesc,
    UpdatedAsc,
    AmountDesc,
}

public sealed record InvestigationListQuery
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public RiskLevel? Risk { get; init; }
    public InvestigationStatus? Status { get; init; }
    public int? AssigneeId { get; init; }
    public bool UnassignedOnly { get; init; }
    public InvestigationSort Sort { get; init; } = InvestigationSort.RiskDesc;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = DefaultPageSize;
}
