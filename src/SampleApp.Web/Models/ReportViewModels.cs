using System.Globalization;
using Microsoft.AspNetCore.Http.Extensions;
using SampleApp.Core.Domain;
using SampleApp.Core.Reports;
using SampleApp.Core.Transactions;

namespace SampleApp.Web.Models;

/// <summary>Parsing for query-string values. Anything that does not parse is ignored, so a hand-edited URL never fails a page.</summary>
internal static class QueryParse
{
    private const string DateFormat = "yyyy-MM-dd";

    public static DateOnly? Date(string? value) =>
        DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    public static string Format(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    public static T? Enum<T>(string? value) where T : struct, Enum =>
        System.Enum.TryParse<T>(value, ignoreCase: true, out var parsed) && System.Enum.IsDefined(parsed) ? parsed : null;

    public static int? Int(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
}

public sealed class DashboardFilter
{
    public string? From { get; set; }
    public string? To { get; set; }

    public DateOnly? ParsedFrom => QueryParse.Date(From);
    public DateOnly? ParsedTo => QueryParse.Date(To);
}

public sealed record DashboardViewModel(DashboardData Data, RangeNotice Notice)
{
    public string FromText => QueryParse.Format(Data.From);
    public string ToText => QueryParse.Format(Data.To);

    public string PercentText => Data.FlaggedPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    public string ReportUrl => "/Reports/Suspicious?" + new QueryBuilder { { "from", FromText }, { "to", ToText } }.ToQueryString().Value?.TrimStart('?');
}

/// <summary>One row of a horizontal bar chart. <see cref="Key"/> is the stable machine name, <see cref="CssClass"/> picks the fill.</summary>
public sealed record BarRow(string Key, string Label, int Value, string CssClass);

public sealed record BarChartViewModel(string Chart, IReadOnlyList<BarRow> Rows)
{
    public int Max => Math.Max(1, Rows.Count == 0 ? 1 : Rows.Max(r => r.Value));
}

public sealed class SuspiciousReportFilter
{
    public string? From { get; set; }
    public string? To { get; set; }
    public string? Risk { get; set; }
    public string? Status { get; set; }
    public string? Page { get; set; }

    public DateOnly? ParsedFrom => QueryParse.Date(From);
    public DateOnly? ParsedTo => QueryParse.Date(To);
    public RiskLevel? ParsedRisk => QueryParse.Enum<RiskLevel>(Risk);
    public InvestigationStatus? ParsedStatus => QueryParse.Enum<InvestigationStatus>(Status);
    public int PageNumber => QueryParse.Int(Page) is > 0 and var page ? page : 1;

    public SuspiciousQuery ToQuery() => new(ParsedFrom, ParsedTo, ParsedRisk, ParsedStatus);

    /// <summary>Only the filters that parsed, in a fixed order, so links never carry junk from the URL.</summary>
    public List<KeyValuePair<string, string>> ToRouteValues()
    {
        var values = new List<KeyValuePair<string, string>>();
        if (ParsedFrom is { } from)
        {
            values.Add(new("from", QueryParse.Format(from)));
        }

        if (ParsedTo is { } to)
        {
            values.Add(new("to", QueryParse.Format(to)));
        }

        if (ParsedRisk is { } risk)
        {
            values.Add(new("risk", risk.ToString()));
        }

        if (ParsedStatus is { } status)
        {
            values.Add(new("status", status.ToString()));
        }

        return values;
    }

    public string QueryString(IEnumerable<KeyValuePair<string, string>>? extra = null)
    {
        var builder = new QueryBuilder(ToRouteValues());
        foreach (var pair in extra ?? [])
        {
            builder.Add(pair.Key, pair.Value);
        }

        return builder.ToQueryString().Value ?? string.Empty;
    }
}

public sealed record SuspiciousReportViewModel(
    SuspiciousReportFilter Filter,
    PagedResult<SuspiciousRow> Result,
    PaginationViewModel Pagination,
    string ExportUrl,
    bool CanExport);
