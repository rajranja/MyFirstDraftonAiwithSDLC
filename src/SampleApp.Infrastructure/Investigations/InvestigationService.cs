using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SampleApp.Core.Domain;
using SampleApp.Core.Investigations;
using SampleApp.Core.Transactions;
using SampleApp.Infrastructure.Data;

namespace SampleApp.Infrastructure.Investigations;

public sealed class InvestigationService : IInvestigationService
{
    private readonly AppDbContext _db;
    private readonly TimeProvider _time;
    private readonly ILogger<InvestigationService> _logger;

    public InvestigationService(AppDbContext db, TimeProvider time, ILogger<InvestigationService> logger)
    {
        _db = db;
        _time = time;
        _logger = logger;
    }

    public async Task<PagedResult<InvestigationListItem>> ListAsync(InvestigationListQuery query, CancellationToken cancellationToken)
    {
        var pageSize = query.PageSize <= 0 ? InvestigationListQuery.DefaultPageSize : Math.Min(query.PageSize, InvestigationListQuery.MaxPageSize);

        var source = _db.Investigations.AsNoTracking().AsQueryable();

        if (query.Risk is { } risk)
        {
            source = source.Where(i => i.RiskLevel == risk && i.Transaction!.Flags.Any());
        }

        if (query.Status is { } status)
        {
            source = source.Where(i => i.Status == status);
        }

        if (query.UnassignedOnly)
        {
            source = source.Where(i => i.AssignedToUserId == null);
        }
        else if (query.AssigneeId is { } assignee)
        {
            source = source.Where(i => i.AssignedToUserId == assignee);
        }

        var total = await source.CountAsync(cancellationToken);
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        var page = Math.Clamp(query.Page, 1, totalPages);

        var ordered = query.Sort switch
        {
            InvestigationSort.UpdatedDesc => source.OrderByDescending(i => i.UpdatedUtc),
            InvestigationSort.UpdatedAsc => source.OrderBy(i => i.UpdatedUtc),
            InvestigationSort.AmountDesc => source.OrderByDescending(i => i.Transaction!.AmountMinor),
            _ => source.OrderByDescending(i => i.RiskScore).ThenByDescending(i => i.UpdatedUtc),
        };

        var items = await ordered
            .ThenByDescending(i => i.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(i => new InvestigationListItem(
                i.Id,
                i.TransactionId,
                i.Transaction!.AccountId,
                i.Transaction.AmountMinor,
                i.Transaction.Currency,
                i.Transaction.TransactionUtc,
                i.Transaction.Flags.Any() ? i.RiskLevel : null,
                i.RiskScore,
                i.Status,
                i.AssignedTo != null ? i.AssignedTo.DisplayName : null,
                i.Transaction.Flags.Count,
                i.Notes.Count,
                i.UpdatedUtc))
            .ToListAsync(cancellationToken);

        return new PagedResult<InvestigationListItem>(items, page, pageSize, total);
    }

    public Task<InvestigationDetail?> GetAsync(int id, CancellationToken cancellationToken) =>
        _db.Investigations.AsNoTracking()
            .Where(i => i.Id == id)
            .Select(i => new InvestigationDetail(
                i.Id,
                i.TransactionId,
                i.Transaction!.AccountId,
                i.Transaction.CounterpartyName,
                i.Transaction.Category!.Name,
                i.Transaction.AmountMinor,
                i.Transaction.Currency,
                i.Transaction.TransactionUtc,
                i.Transaction.Location,
                i.Transaction.Channel,
                i.Transaction.Flags.Any() ? i.RiskLevel : null,
                i.RiskScore,
                i.Status,
                i.AssignedToUserId,
                i.AssignedTo != null ? i.AssignedTo.DisplayName : null,
                i.UpdatedUtc,
                i.Transaction.Flags.OrderByDescending(f => f.Points).ThenBy(f => f.Id)
                    .Select(f => new FlagDetail(f.Rule!.Name, f.Reason, f.Points)).ToList(),
                i.Notes.OrderByDescending(n => n.CreatedUtc).ThenByDescending(n => n.Id)
                    .Select(n => new NoteItem(n.Id, n.Author!.DisplayName, n.Text, n.CreatedUtc)).ToList(),
                i.StatusChanges.OrderBy(c => c.ChangedUtc).ThenBy(c => c.Id)
                    .Select(c => new StatusChangeItem(c.FromStatus, c.ToStatus, c.ChangedBy!.DisplayName, c.ChangedUtc)).ToList()))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<AssigneeOption>> GetAssigneesAsync(CancellationToken cancellationToken) =>
        await _db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.Role == UserRole.FraudAnalyst)
            .OrderBy(u => u.DisplayName)
            .Select(u => new AssigneeOption(u.Id, u.DisplayName))
            .ToListAsync(cancellationToken);

    public async Task<InvestigationActionResult> AddNoteAsync(int id, string text, int authorUserId, CancellationToken cancellationToken)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        var investigation = await _db.Investigations.SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (investigation is null)
        {
            return InvestigationActionResult.NotFound;
        }

        if (trimmed.Length == 0 || trimmed.Length > IInvestigationService.MaxNoteLength)
        {
            return InvestigationActionResult.InvalidInput;
        }

        var now = Now();
        _db.Notes.Add(new InvestigationNote { InvestigationId = id, AuthorUserId = authorUserId, Text = trimmed, CreatedUtc = now });
        investigation.UpdatedUtc = now;
        await _db.SaveChangesAsync(cancellationToken);

        // The note text is never logged.
        _logger.LogInformation("Note added to investigation {InvestigationId} by user {UserId}", id, authorUserId);
        return InvestigationActionResult.Success;
    }

    public async Task<InvestigationActionResult> ChangeStatusAsync(
        int id, InvestigationStatus expectedCurrent, InvestigationStatus target, int userId, CancellationToken cancellationToken)
    {
        var investigation = await _db.Investigations.SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (investigation is null)
        {
            return InvestigationActionResult.NotFound;
        }

        if (investigation.Status != expectedCurrent)
        {
            return InvestigationActionResult.StaleStatus;
        }

        if (!InvestigationTransitions.CanTransition(investigation.Status, target))
        {
            return InvestigationActionResult.InvalidTransition;
        }

        var now = Now();
        _db.StatusChanges.Add(new StatusChange
        {
            InvestigationId = id,
            FromStatus = investigation.Status,
            ToStatus = target,
            ChangedByUserId = userId,
            ChangedUtc = now,
        });
        investigation.Status = target;
        investigation.UpdatedUtc = now;
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Investigation {InvestigationId} status {FromStatus} -> {ToStatus} by user {UserId}", id, expectedCurrent, target, userId);
        return InvestigationActionResult.Success;
    }

    public async Task<InvestigationActionResult> AssignToAsync(int id, int userId, CancellationToken cancellationToken)
    {
        var investigation = await _db.Investigations.SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (investigation is null)
        {
            return InvestigationActionResult.NotFound;
        }

        investigation.AssignedToUserId = userId;
        investigation.UpdatedUtc = Now();
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Investigation {InvestigationId} assigned to user {UserId}", id, userId);
        return InvestigationActionResult.Success;
    }

    public async Task<InvestigationActionResult> ReleaseAsync(int id, int userId, CancellationToken cancellationToken)
    {
        var investigation = await _db.Investigations.SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (investigation is null)
        {
            return InvestigationActionResult.NotFound;
        }

        if (investigation.AssignedToUserId != userId)
        {
            return InvestigationActionResult.NotAssignedToCaller;
        }

        investigation.AssignedToUserId = null;
        investigation.UpdatedUtc = Now();
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Investigation {InvestigationId} released by user {UserId}", id, userId);
        return InvestigationActionResult.Success;
    }

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;
}
