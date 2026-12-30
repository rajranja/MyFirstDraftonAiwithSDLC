using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Core.Reports;
using SampleApp.Web.Models;
using SampleApp.Web.Security;

namespace SampleApp.Web.Controllers;

public class HomeController : Controller
{
    private readonly IReportService _reports;
    private readonly TimeProvider _time;

    public HomeController(IReportService reports, TimeProvider time)
    {
        _reports = reports;
        _time = time;
    }

    /// <summary>The dashboard: figures for the chosen date range, or the configured default range.</summary>
    [Authorize(Policy = PolicyNames.ViewDashboard)]
    public async Task<IActionResult> Index(DashboardFilter filter, CancellationToken cancellationToken)
    {
        var defaultDays = await _reports.GetDefaultRangeDaysAsync(cancellationToken);
        var today = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);
        var range = DashboardRange.Resolve(filter.ParsedFrom, filter.ParsedTo, defaultDays, today);
        var data = await _reports.GetDashboardAsync(range.From, range.To, cancellationToken);
        return View(new DashboardViewModel(data, range.Notice));
    }

    public IActionResult Privacy()
    {
        return View();
    }

    // Anonymous: error pages must render for visitors who are not signed in.
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = RequestId() });
    }

    /// <summary>Target of the status-code pages middleware; the original status code is preserved on the response.</summary>
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Status(int code)
    {
        var model = code switch
        {
            404 => new ErrorViewModel { StatusCode = 404, Heading = "Page not found", Message = "The page you requested could not be found." },
            403 => new ErrorViewModel { StatusCode = 403, Heading = "Access denied", Message = "You do not have permission to view this page." },
            _ => new ErrorViewModel { StatusCode = code, Heading = "Something went wrong", Message = "The request could not be completed." },
        };
        model.RequestId = RequestId();
        return View("Error", model);
    }

    private string RequestId() => Activity.Current?.Id ?? HttpContext.TraceIdentifier;
}
