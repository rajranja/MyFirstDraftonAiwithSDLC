using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SampleApp.Core.Domain;
using SampleApp.Core.Reports;
using SampleApp.Core.Transactions;
using SampleApp.Infrastructure.Data;

namespace SampleApp.Infrastructure.Reports;

public sealed class ReportService : IReportService
{
    private const int DefaultRangeDays = 30;
    private const int MaxDailyDays = 31;

    private readonly AppDbContext _db;

    public ReportService(AppDbContext db) => _db = db;

    public async Task<int> GetDefaultRangeDaysAsync(CancellationToken cancellationToken)
    {
        var value = await _db.Settings.AsNoTracking()
            .Where(s => s.Key == SettingKeys.DashboardDefaultRangeDays)
            .Select(s => s.Value)
            .SingleOrDefaultAsync(cancellationToken);
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days is >= 1 and <= DashboardRange.MaxDays
            ? days
            : DefaultRangeDays;
    }

    public async Task<DashboardData> GetDashboardAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var (start, end) = Bounds(from, to);
        var inRange = _db.Transactions.AsNoTracking().Where(t => t.TransactionUtc >= start && t.TransactionUtc < end);
        var flagged = inRange.Where(t => t.Flags.Any());

        var total = await inRange.CountAsync(cancellationToken);
        var flaggedCount = await flagged.CountAsync(cancellationToken);

        var riskRows = await flagged.Where(t => t.Investigation != null)
            .GroupBy(t => t.Investigation!.RiskLevel)
            .Select(g => new { Level = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var statusRows = await flagged.Where(t => t.Investigation != null)
            .GroupBy(t => t.Investigation!.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var byRisk = Enum.GetValues<RiskLevel>().ToDictionary(l => l, l => riskRows.Where(r => r.Level == l).Sum(r => r.Count));
        var byStatus = Enum.GetValues<InvestigationStatus>().ToDictionary(s => s, s => statusRows.Where(r => r.Status == s).Sum(r => r.Count));

        var totalByDay = await inRange.GroupBy(t => t.TransactionUtc.Date)
            .Select(g => new { Day = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var flaggedByDay = await flagged.GroupBy(t => t.TransactionUtc.Date)
            .Select(g => new { Day = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var topRules = await _db.Flags.AsNoTracking()
            .Where(f => f.Transaction!.TransactionUtc >= start && f.Transaction.TransactionUtc < end)
            .GroupBy(f => new { f.Rule!.Code, f.Rule.Name })
            .Select(g => new { g.Key.Code, g.Key.Name, Count = g.Count() })
            .OrderByDescending(r => r.Count).ThenBy(r => r.Code)
            .Take(IReportService.TopCount)
            .ToListAsync(cancellationToken);

        var topAccounts = await flagged
            .GroupBy(t => t.AccountId)
            .Select(g => new { AccountId = g.Key, Count = g.Count() })
            .OrderByDescending(a => a.Count).ThenBy(a => a.AccountId)
            .Take(IReportService.TopCount)
            .ToListAsync(cancellationToken);

        var granularity = to.DayNumber - from.DayNumber + 1 > MaxDailyDays ? TrendGranularity.Week : TrendGranularity.Day;
        var trend = BuildTrend(from, to, granularity,
            totalByDay.ToDictionary(r => DateOnly.FromDateTime(r.Day), r => r.Count),
            flaggedByDay.ToDictionary(r => DateOnly.FromDateTime(r.Day), r => r.Count));

        return new DashboardData(
            from,
            to,
            total,
            flaggedCount,
            byRisk,
            byStatus,
            granularity,
            trend,
            topRules.Select(r => new RuleCount(r.Code, r.Name, r.Count)).ToList(),
            topAccounts.Select(a => new AccountCount(a.AccountId, a.Count)).ToList());
    }

    public async Task<PagedResult<SuspiciousRow>> GetSuspiciousAsync(SuspiciousQuery query, int page, int pageSize, CancellationToken cancellationToken)
    {
        pageSize = Math.Clamp(pageSize, 1, TransactionListQuery.MaxPageSize);
        var ordered = Ordered(query);
        var totalCount = await ordered.CountAsync(cancellationToken);
        var pageQuery = ordered.Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize);
        return new PagedResult<SuspiciousRow>(await LoadRowsAsync(pageQuery, cancellationToken), Math.Max(page, 1), pageSize, totalCount);
    }

    public async Task<SuspiciousExport> ExportSuspiciousAsync(SuspiciousQuery query, CancellationToken cancellationToken)
    {
        var rows = await LoadRowsAsync(Ordered(query).Take(IReportService.MaxExportRows + 1), cancellationToken);
        return rows.Count > IReportService.MaxExportRows
            ? new SuspiciousExport(rows.Take(IReportService.MaxExportRows).ToList(), Truncated: true)
            : new SuspiciousExport(rows, Truncated: false);
    }

    private static (DateTime Start, DateTime EndExclusive) Bounds(DateOnly from, DateOnly to) =>
        (from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));

    private static List<TrendPoint> BuildTrend(
        DateOnly from,
        DateOnly to,
        TrendGranularity granularity,
        Dictionary<DateOnly, int> totals,
        Dictionary<DateOnly, int> flagged)
    {
        var step = granularity == TrendGranularity.Day ? 1 : 7;
        var first = granularity == TrendGranularity.Day ? from : MondayOf(from);
        var points = new List<TrendPoint>();
        for (var start = first; start <= to; start = start.AddDays(step))
        {
            var bucketTotal = 0;
            var bucketFlagged = 0;
            for (var day = start; day < start.AddDays(step); day = day.AddDays(1))
            {
                bucketTotal += totals.GetValueOrDefault(day);
                bucketFlagged += flagged.GetValueOrDefault(day);
            }

            points.Add(new TrendPoint(start, bucketTotal, bucketFlagged));
        }

        return points;
    }

    private static DateOnly MondayOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    /// <summary>Flagged transactions matching the filters: highest score first, then newest, then id for a stable order.</summary>
    private IQueryable<Transaction> Ordered(SuspiciousQuery query)
    {
        var rows = _db.Transactions.AsNoTracking().Where(t => t.Flags.Any() && t.Investigation != null);
        if (query.From is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            rows = rows.Where(t => t.TransactionUtc >= start);
        }

        if (query.To is { } to)
        {
            var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            rows = rows.Where(t => t.TransactionUtc < end);
        }

        if (query.Risk is { } risk)
        {
            rows = rows.Where(t => t.Investigation!.RiskLevel == risk);
        }

        if (query.Status is { } status)
        {
            rows = rows.Where(t => t.Investigation!.Status == status);
        }

        return rows.OrderByDescending(t => t.Investigation!.RiskScore).ThenByDescending(t => t.TransactionUtc).ThenByDescending(t => t.Id);
    }

    private async Task<List<SuspiciousRow>> LoadRowsAsync(IQueryable<Transaction> ordered, CancellationToken cancellationToken)
    {
        var rows = await ordered.Select(t => new
        {
            t.Id,
            t.TransactionUtc,
            t.AccountId,
            Counterparty = t.CounterpartyName,
            Category = t.Category!.Name,
            t.AmountMinor,
            t.Currency,
            t.Location,
            t.Channel,
            t.Investigation!.RiskScore,
            t.Investigation.RiskLevel,
            t.Investigation.Status,
        }).ToListAsync(cancellationToken);

        var flags = await ordered.SelectMany(t => t.Flags.Select(f => new { f.TransactionId, f.Rule!.Code })).ToListAsync(cancellationToken);
        var rulesByTransaction = flags.GroupBy(f => f.TransactionId)
            .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(f => f.Code).Distinct().Order(StringComparer.Ordinal)));

        return rows.Select(r => new SuspiciousRow(
            r.Id,
            DateTime.SpecifyKind(r.TransactionUtc, DateTimeKind.Utc),
            r.AccountId,
            r.Counterparty,
            r.Category,
            r.AmountMinor,
            r.Currency,
            r.Location,
            r.Channel,
            r.RiskScore,
            r.RiskLevel,
            r.Status,
            rulesByTransaction.GetValueOrDefault(r.Id, string.Empty))).ToList();
    }
}
