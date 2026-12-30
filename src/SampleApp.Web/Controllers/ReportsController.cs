using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Core.Reports;
using SampleApp.Web.Models;
using SampleApp.Web.Security;

namespace SampleApp.Web.Controllers;

[Route("Reports")]
public sealed class ReportsController : Controller
{
    private const int PageSize = 20;

    private readonly IReportService _reports;
    private readonly IAuthorizationService _authorization;
    private readonly TimeProvider _time;
    private readonly ILogger<ReportsController> _logger;

    public ReportsController(IReportService reports, IAuthorizationService authorization, TimeProvider time, ILogger<ReportsController> logger)
    {
        _reports = reports;
        _authorization = authorization;
        _time = time;
        _logger = logger;
    }

    [HttpGet("Suspicious")]
    [Authorize(Policy = PolicyNames.ViewDashboard)]
    public async Task<IActionResult> Suspicious(SuspiciousReportFilter filter, CancellationToken cancellationToken)
    {
        var result = await _reports.GetSuspiciousAsync(filter.ToQuery(), filter.PageNumber, PageSize, cancellationToken);
        var pagination = new PaginationViewModel(result.Page, result.TotalPages, page =>
            "/Reports/Suspicious" + filter.QueryString([new("page", page.ToString(System.Globalization.CultureInfo.InvariantCulture))]));
        var canExport = (await _authorization.AuthorizeAsync(User, PolicyNames.ExportReports)).Succeeded;

        return View(new SuspiciousReportViewModel(filter, result, pagination, "/Reports/Suspicious/Export" + filter.QueryString(), canExport));
    }

    [HttpGet("Suspicious/Export")]
    [Authorize(Policy = PolicyNames.ExportReports)]
    public async Task<IActionResult> Export(SuspiciousReportFilter filter, CancellationToken cancellationToken)
    {
        var export = await _reports.ExportSuspiciousAsync(filter.ToQuery(), cancellationToken);
        var csv = SuspiciousCsvWriter.Write(export.Rows);

        // UTF-8 with a byte-order mark so Excel reads non-ASCII text correctly. The file name is generated here, never taken from the request.
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        var fileName = $"suspicious-activity-{_time.GetUtcNow():yyyyMMdd-HHmmss}.csv";

        _logger.LogInformation("Suspicious activity report exported by user {UserId}: {RowCount} rows", User.GetUserId(), export.Rows.Count);
        return File(bytes, "text/csv; charset=utf-8", fileName);
    }
}
