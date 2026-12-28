using System.Globalization;
using SampleApp.Core.Domain;
using SampleApp.Core.Transactions;

namespace SampleApp.Web.Models;

/// <summary>
/// Query-string filter for the list. Every value is text, so a hand-edited URL can never make the page fail:
/// anything that does not parse is ignored.
/// </summary>
public sealed class TransactionListFilter
{
    private const int MaxSearchLength = 100;

    public string? Search { get; set; }
    public string? From { get; set; }
    public string? To { get; set; }
    public string? MinAmount { get; set; }
    public string? MaxAmount { get; set; }
    public string? CategoryId { get; set; }
    public string? Risk { get; set; }
    public string? FlaggedOnly { get; set; }
    public string? Sort { get; set; }
    public string? Page { get; set; }
    public string? PageSize { get; set; }

    public TransactionListQuery ToQuery()
    {
        var search = Search?.Trim();
        if (search is { Length: > MaxSearchLength })
        {
            search = search[..MaxSearchLength];
        }

        return new TransactionListQuery
        {
            Search = string.IsNullOrEmpty(search) ? null : search,
            FromUtc = ParseDate(From),
            ToUtc = ParseDate(To)?.AddDays(1).AddTicks(-1),
            MinAmountMinor = ParseMinor(MinAmount),
            MaxAmountMinor = ParseMinor(MaxAmount),
            CategoryId = ParseInt(CategoryId),
            Risk = ParseEnum<RiskLevel>(Risk),
            FlaggedOnly = string.Equals(FlaggedOnly, "true", StringComparison.OrdinalIgnoreCase),
            Sort = ParseEnum<TransactionSort>(Sort) ?? TransactionSort.DateDesc,
            Page = ParseInt(Page) ?? 1,
            PageSize = ParseInt(PageSize) ?? TransactionListQuery.DefaultPageSize,
        };
    }

    /// <summary>The non-empty filter values as route values, so pagination links keep the filter.</summary>
    public IDictionary<string, object?> ToRouteValues()
    {
        var values = new Dictionary<string, object?>();
        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                values[key] = value;
            }
        }

        Add("search", Search);
        Add("from", From);
        Add("to", To);
        Add("minAmount", MinAmount);
        Add("maxAmount", MaxAmount);
        Add("categoryId", CategoryId);
        Add("risk", Risk);
        Add("flaggedOnly", FlaggedOnly);
        Add("sort", Sort);
        Add("pageSize", PageSize);
        return values;
    }

    private static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static DateTime? ParseDate(string? value) =>
        DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            ? date
            : null;

    private static long? ParseMinor(string? value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
        && amount >= 0 && amount <= 1_000_000_000_000m
            ? (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero)
            : null;

    private static T? ParseEnum<T>(string? value) where T : struct, Enum =>
        Enum.TryParse<T>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) ? parsed : null;
}
