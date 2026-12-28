using SampleApp.Core.Domain;
using SampleApp.Core.Transactions;

namespace SampleApp.Core.Investigations;

public interface IInvestigationService
{
    public const int MaxNoteLength = 2000;

    Task<PagedResult<InvestigationListItem>> ListAsync(InvestigationListQuery query, CancellationToken cancellationToken);

    Task<InvestigationDetail?> GetAsync(int id, CancellationToken cancellationToken);

    /// <summary>Active Fraud Analysts, for the assignee filter.</summary>
    Task<IReadOnlyList<AssigneeOption>> GetAssigneesAsync(CancellationToken cancellationToken);

    Task<InvestigationActionResult> AddNoteAsync(int id, string text, int authorUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Changes the status if <paramref name="expectedCurrent"/> is still the current status and the transition is allowed.
    /// Records who changed it, from/to and when.
    /// </summary>
    Task<InvestigationActionResult> ChangeStatusAsync(
        int id, InvestigationStatus expectedCurrent, InvestigationStatus target, int userId, CancellationToken cancellationToken);

    Task<InvestigationActionResult> AssignToAsync(int id, int userId, CancellationToken cancellationToken);

    /// <summary>Clears the assignee. Only the current assignee may release.</summary>
    Task<InvestigationActionResult> ReleaseAsync(int id, int userId, CancellationToken cancellationToken);
}
