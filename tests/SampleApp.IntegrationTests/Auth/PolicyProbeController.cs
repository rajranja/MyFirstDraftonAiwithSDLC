using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Web.Security;

namespace SampleApp.IntegrationTests.Auth;

/// <summary>
/// Test-only endpoints, added to the app through an application part. Each one is protected exactly the way real
/// controllers will be (an attribute naming a permission policy), so the real cookie and authorization pipeline is tested.
/// </summary>
[Route("_test")]
public sealed class PolicyProbeController : Controller
{
    [HttpGet("anyone")]
    public IActionResult Anyone() => Content("ok");

    [HttpGet("viewdashboard")]
    [Authorize(Policy = PolicyNames.ViewDashboard)]
    public IActionResult ViewDashboard() => Content("ok");

    [HttpGet("viewtransactions")]
    [Authorize(Policy = PolicyNames.ViewTransactions)]
    public IActionResult ViewTransactions() => Content("ok");

    [HttpGet("addtransactions")]
    [Authorize(Policy = PolicyNames.AddTransactions)]
    public IActionResult AddTransactions() => Content("ok");

    [HttpGet("viewinvestigations")]
    [Authorize(Policy = PolicyNames.ViewInvestigations)]
    public IActionResult ViewInvestigations() => Content("ok");

    [HttpGet("investigate")]
    [Authorize(Policy = PolicyNames.Investigate)]
    public IActionResult Investigate() => Content("ok");

    [HttpGet("managesystem")]
    [Authorize(Policy = PolicyNames.ManageSystem)]
    public IActionResult ManageSystem() => Content("ok");

    [HttpGet("exportreports")]
    [Authorize(Policy = PolicyNames.ExportReports)]
    public IActionResult ExportReports() => Content("ok");

    /// <summary>Has no antiforgery attribute on purpose: the global filter must reject it without a token.</summary>
    [HttpPost("post")]
    public IActionResult Post() => Content("posted");
}
