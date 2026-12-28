using System.Globalization;
using SampleApp.Core.Domain;
using SampleApp.Core.Investigations;

namespace SampleApp.Web.Models;

/// <summary>Query-string filter for the queue. All values are text so a hand-edited URL can never fail the page.</summary>
public sealed class InvestigationListFilter
{
    public const string UnassignedValue = "unassigned";

    public string? Risk { get; set; }
    public string? Status { get; set; }
    public string? Assignee { get; set; }
    public string? Sort { get; set; }
    public string? Page { get; set; }
    public string? PageSize { get; set; }

    public InvestigationListQuery ToQuery()
    {
        var unassigned = string.Equals(Assignee, UnassignedValue, StringComparison.OrdinalIgnoreCase);
        return new InvestigationListQuery
        {
            Risk = ParseEnum<RiskLevel>(Risk),
            Status = ParseEnum<InvestigationStatus>(Status),
            UnassignedOnly = unassigned,
            AssigneeId = unassigned ? null : ParseInt(Assignee),
            Sort = ParseEnum<InvestigationSort>(Sort) ?? InvestigationSort.RiskDesc,
            Page = ParseInt(Page) ?? 1,
            PageSize = ParseInt(PageSize) ?? InvestigationListQuery.DefaultPageSize,
        };
    }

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

        Add("risk", Risk);
        Add("status", Status);
        Add("assignee", Assignee);
        Add("sort", Sort);
        Add("pageSize", PageSize);
        return values;
    }

    private static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static T? ParseEnum<T>(string? value) where T : struct, Enum =>
        Enum.TryParse<T>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) ? parsed : null;
}
