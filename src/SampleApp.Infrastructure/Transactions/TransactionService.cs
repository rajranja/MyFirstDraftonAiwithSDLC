using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SampleApp.Core.Domain;
using SampleApp.Core.Transactions;
using SampleApp.Infrastructure.Data;

namespace SampleApp.Infrastructure.Transactions;

public sealed class TransactionService : ITransactionService
{
    private readonly AppDbContext _db;
    private readonly RuleRunner _runner;
    private readonly TimeProvider _time;
    private readonly ILogger<TransactionService> _logger;

    public TransactionService(AppDbContext db, RuleRunner runner, TimeProvider time, ILogger<TransactionService> logger)
    {
        _db = db;
        _runner = runner;
        _time = time;
        _logger = logger;
    }

    public async Task<TransactionOutcome?> CreateAsync(NewTransaction transaction, int createdByUserId, CancellationToken cancellationToken)
    {
        var categoryIsActive = await _db.Categories.AsNoTracking()
            .AnyAsync(c => c.Id == transaction.CategoryId && c.IsActive, cancellationToken);
        if (!categoryIsActive)
        {
            return null;
        }

        var now = Now();
        var entity = new Transaction
        {
            AccountId = transaction.AccountId,
            CounterpartyName = transaction.CounterpartyName,
            CategoryId = transaction.CategoryId,
            AmountMinor = transaction.AmountMinor,
            Currency = transaction.Currency,
            TransactionUtc = transaction.TransactionUtc,
            Location = transaction.Location,
            Channel = transaction.Channel,
            Source = TransactionSource.Manual,
            CreatedByUserId = createdByUserId,
            CreatedUtc = now,
        };

        var ruleSet = await _runner.LoadRuleSetAsync(cancellationToken);
        var history = await _runner.LoadHistoryAsync(entity.AccountId, excludeId: null, cancellationToken);
        var result = _runner.Analyze(entity, history, ruleSet);
        RuleRunner.Apply(entity, result, ruleSet, now);
        _db.Transactions.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Transaction {TransactionId} saved for account {Account} with {FlagCount} flags and risk {RiskLevel}",
            entity.Id, AccountMask.Mask(entity.AccountId), result.Flags.Count, result.Level?.ToString() ?? "Clean");
        return new TransactionOutcome(entity.Id, result.Score, result.Level, result.Flags.Count);
    }

    public async Task<TransactionOutcome?> RerunRulesAsync(int transactionId, CancellationToken cancellationToken)
    {
        var entity = await _db.Transactions
            .Include(t => t.Flags)
            .Include(t => t.Investigation)
            .SingleOrDefaultAsync(t => t.Id == transactionId, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var ruleSet = await _runner.LoadRuleSetAsync(cancellationToken);
        var history = await _runner.LoadHistoryAsync(entity.AccountId, entity.Id, cancellationToken);
        var result = _runner.Analyze(entity, history, ruleSet);

        // Replace the flags in one save, so a re-run can never leave duplicates behind.
        _db.Flags.RemoveRange(entity.Flags);
        entity.Flags.Clear();
        RuleRunner.Apply(entity, result, ruleSet, Now());
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Rules re-run for transaction {TransactionId} (account {Account}): {FlagCount} flags, risk {RiskLevel}",
            entity.Id, AccountMask.Mask(entity.AccountId), result.Flags.Count, result.Level?.ToString() ?? "Clean");
        return new TransactionOutcome(entity.Id, result.Score, result.Level, result.Flags.Count);
    }

    public async Task<PagedResult<TransactionListItem>> ListAsync(TransactionListQuery query, CancellationToken cancellationToken)
    {
        var pageSize = query.PageSize <= 0 ? TransactionListQuery.DefaultPageSize : Math.Min(query.PageSize, TransactionListQuery.MaxPageSize);

        var source = _db.Transactions.AsNoTracking().AsQueryable();

        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            var pattern = "%" + EscapeLike(search) + "%";
            source = source.Where(t =>
                EF.Functions.Like(t.AccountId, pattern, "\\")
                || (t.CounterpartyName != null && EF.Functions.Like(t.CounterpartyName, pattern, "\\"))
                || (t.ExternalRef != null && EF.Functions.Like(t.ExternalRef, pattern, "\\")));
        }

        if (query.FromUtc is { } from)
        {
            source = source.Where(t => t.TransactionUtc >= from);
        }

        if (query.ToUtc is { } to)
        {
            source = source.Where(t => t.TransactionUtc <= to);
        }

        if (query.MinAmountMinor is { } min)
        {
            source = source.Where(t => t.AmountMinor >= min);
        }

        if (query.MaxAmountMinor is { } max)
        {
            source = source.Where(t => t.AmountMinor <= max);
        }

        if (query.CategoryId is { } categoryId)
        {
            source = source.Where(t => t.CategoryId == categoryId);
        }

        if (query.Risk is { } risk)
        {
            source = source.Where(t => t.Flags.Any() && t.Investigation != null && t.Investigation.RiskLevel == risk);
        }
        else if (query.FlaggedOnly)
        {
            source = source.Where(t => t.Flags.Any());
        }

        var total = await source.CountAsync(cancellationToken);
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        var page = Math.Clamp(query.Page, 1, totalPages);

        var ordered = query.Sort switch
        {
            TransactionSort.DateAsc => source.OrderBy(t => t.TransactionUtc),
            TransactionSort.AmountDesc => source.OrderByDescending(t => t.AmountMinor),
            TransactionSort.AmountAsc => source.OrderBy(t => t.AmountMinor),
            TransactionSort.RiskDesc => source.OrderByDescending(t => t.Investigation == null ? 0 : t.Investigation.RiskScore),
            TransactionSort.AccountAsc => source.OrderBy(t => t.AccountId),
            _ => source.OrderByDescending(t => t.TransactionUtc),
        };

        var items = await ordered
            .ThenByDescending(t => t.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(t => new TransactionListItem(
                t.Id,
                t.AccountId,
                t.CounterpartyName,
                t.Category!.Name,
                t.AmountMinor,
                t.Currency,
                t.TransactionUtc,
                t.Location,
                t.Flags.Any() && t.Investigation != null ? t.Investigation.RiskLevel : null,
                t.Flags.Any() && t.Investigation != null ? t.Investigation.RiskScore : null,
                t.Flags.Count))
            .ToListAsync(cancellationToken);

        return new PagedResult<TransactionListItem>(items, page, pageSize, total);
    }

    public Task<TransactionDetail?> GetAsync(int id, CancellationToken cancellationToken) =>
        _db.Transactions.AsNoTracking()
            .Where(t => t.Id == id)
            .Select(t => new TransactionDetail(
                t.Id,
                t.AccountId,
                t.CounterpartyName,
                t.ExternalRef,
                t.Category!.Name,
                t.AmountMinor,
                t.Currency,
                t.TransactionUtc,
                t.Location,
                t.Channel,
                t.Source,
                t.CreatedBy!.DisplayName,
                t.CreatedUtc,
                t.Investigation == null ? 0 : t.Investigation.RiskScore,
                t.Flags.Any() && t.Investigation != null ? t.Investigation.RiskLevel : null,
                t.Flags.OrderByDescending(f => f.Points).ThenBy(f => f.Id)
                    .Select(f => new FlagDetail(f.Rule!.Name, f.Reason, f.Points)).ToList(),
                t.Investigation == null ? null : new InvestigationSummary(t.Investigation.Id, t.Investigation.Status)))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<CategoryOption>> GetActiveCategoriesAsync(CancellationToken cancellationToken) =>
        await _db.Categories.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .Select(c => new CategoryOption(c.Id, c.Name))
            .ToListAsync(cancellationToken);

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
