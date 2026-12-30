using SampleApp.Core.Transactions;

namespace SampleApp.Core.Reports;

public interface IReportService
{
    public const int MaxExportRows = 50_000;
    public const int TopCount = 5;

    /// <summary>The configured default dashboard range in days (<c>Dashboard.DefaultRangeDays</c>), or 30 if unset or invalid.</summary>
    Task<int> GetDefaultRangeDaysAsync(CancellationToken cancellationToken);

    Task<DashboardData> GetDashboardAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>Flagged transactions that match the filters, highest risk score first, then newest.</summary>
    Task<PagedResult<SuspiciousRow>> GetSuspiciousAsync(SuspiciousQuery query, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>The same rows and order as the screen, without paging, up to <see cref="MaxExportRows"/>.</summary>
    Task<SuspiciousExport> ExportSuspiciousAsync(SuspiciousQuery query, CancellationToken cancellationToken);
}
