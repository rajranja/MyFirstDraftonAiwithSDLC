using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Core.Admin;
using SampleApp.Web.Models;
using SampleApp.Web.Security;

namespace SampleApp.Web.Controllers;

[Route("Admin/Settings")]
[Authorize(Policy = PolicyNames.ManageSystem)]
public sealed class AdminSettingsController : Controller
{
    private readonly ISettingsAdminService _settings;

    public AdminSettingsController(ISettingsAdminService settings) => _settings = settings;

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var items = await _settings.GetAllAsync(cancellationToken);
        return View(new SettingsViewModel(items, items.ToDictionary(i => i.Key, i => i.Value), new Dictionary<string, string>()));
    }

    [HttpPost("")]
    public async Task<IActionResult> Save(CancellationToken cancellationToken)
    {
        // Only the known setting keys are read from the form; anything else posted is ignored.
        var submitted = SettingsValidator.Keys.ToDictionary(key => key, key => Request.Form[key].ToString(), StringComparer.Ordinal);

        var result = await _settings.UpdateAsync(submitted, cancellationToken);
        if (result.Succeeded)
        {
            TempData["Success"] = "Settings saved.";
            return RedirectToAction(nameof(Index));
        }

        var items = await _settings.GetAllAsync(cancellationToken);
        return View("Index", new SettingsViewModel(items, submitted, result.Errors));
    }
}
