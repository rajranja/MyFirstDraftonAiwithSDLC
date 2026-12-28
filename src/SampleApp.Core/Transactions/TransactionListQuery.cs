using SampleApp.Core.Domain;

namespace SampleApp.Core.Transactions;

public enum TransactionSort
{
    DateDesc = 0,
    DateAsc,
    AmountDesc,
    AmountAsc,
    RiskDesc,
    AccountAsc,
}

public sealed record TransactionListQuery
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public string? Search { get; init; }
    public DateTime? FromUtc { get; init; }
    public DateTime? ToUtc { get; init; }
    public long? MinAmountMinor { get; init; }
    public long? MaxAmountMinor { get; init; }
    public int? CategoryId { get; init; }
    public RiskLevel? Risk { get; init; }
    public bool FlaggedOnly { get; init; }
    public TransactionSort Sort { get; init; } = TransactionSort.DateDesc;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = DefaultPageSize;
}
