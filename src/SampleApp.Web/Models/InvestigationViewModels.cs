using SampleApp.Core.Domain;
using SampleApp.Core.Investigations;
using SampleApp.Core.Transactions;

namespace SampleApp.Web.Models;

public sealed record InvestigationListViewModel(
    InvestigationListFilter Filter,
    PagedResult<InvestigationListItem> Result,
    PaginationViewModel Pagination,
    IReadOnlyList<AssigneeOption> Assignees);

public sealed record InvestigationDetailsViewModel(
    InvestigationDetail Detail,
    bool CanInvestigate,
    int CurrentUserId,
    IReadOnlyList<InvestigationStatus> NextStatuses,
    string? NoteText)
{
    public bool IsAssignedToCurrentUser => Detail.AssignedToUserId == CurrentUserId;
}
