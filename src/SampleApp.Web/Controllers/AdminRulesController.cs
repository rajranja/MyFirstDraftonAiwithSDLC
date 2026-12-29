using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Core.Admin;
using SampleApp.Core.Domain;
using SampleApp.Web.Models;
using SampleApp.Web.Security;

namespace SampleApp.Web.Controllers;

[Route("Admin/Rules")]
[Authorize(Policy = PolicyNames.ManageSystem)]
public sealed class AdminRulesController : Controller
{
    private const string WeightMessage = "Weight must be a whole number between 1 and 100.";
    private const string SaveFailedMessage = "The rule could not be saved. Check the values and try again.";

    private readonly IRuleAdminService _rules;

    public AdminRulesController(IRuleAdminService rules) => _rules = rules;

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await _rules.ListAsync(cancellationToken));

    [HttpGet("Create")]
    public IActionResult Create() => View(new RuleFormModel { Weight = "20" });

    [HttpPost("Create")]
    public async Task<IActionResult> Create(RuleFormModel form, CancellationToken cancellationToken)
    {
        ValidateCommon(form);
        var code = form.Code?.Trim() ?? string.Empty;
        if (code.Length > 0 && !RuleParametersValidator.IsValidCode(code))
        {
            ModelState.AddModelError(nameof(form.Code), "Code must be 2 to 50 characters: capital letters, digits and underscores only.");
        }

        if (form.Type is { } type)
        {
            ValidateParameters(form, type);
        }

        if (!ModelState.IsValid)
        {
            return View(form);
        }

        var input = new RuleCreateInput(code, form.Name!, form.Description!, form.Type!.Value, form.ParametersJson!, form.ParsedWeight!.Value, form.IsEnabled);
        var outcome = await _rules.CreateAsync(input, cancellationToken);
        if (outcome.Result == AdminResult.Duplicate)
        {
            ModelState.AddModelError(nameof(form.Code), "A rule with this code already exists.");
            return View(form);
        }

        if (!outcome.Succeeded)
        {
            ModelState.AddModelError(string.Empty, SaveFailedMessage);
            return View(form);
        }

        TempData["Success"] = $"Rule '{code}' created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("{id:int}/Edit")]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var rule = await _rules.GetAsync(id, cancellationToken);
        if (rule is null)
        {
            return NotFound();
        }

        SetFixedFields(rule);
        return View(new RuleFormModel
        {
            Name = rule.Name,
            Description = rule.Description,
            ParametersJson = rule.ParametersJson,
            Weight = rule.Weight.ToString(System.Globalization.CultureInfo.InvariantCulture),
            IsEnabled = rule.IsEnabled,
        });
    }

    [HttpPost("{id:int}/Edit")]
    public async Task<IActionResult> Edit(int id, RuleFormModel form, CancellationToken cancellationToken)
    {
        var rule = await _rules.GetAsync(id, cancellationToken);
        if (rule is null)
        {
            return NotFound();
        }

        // Code and type are fixed after creation: whatever the browser posts for them is ignored.
        ModelState.Remove(nameof(form.Code));
        ModelState.Remove(nameof(form.Type));
        SetFixedFields(rule);
        ValidateCommon(form);
        ValidateParameters(form, rule.Type);
        if (!ModelState.IsValid)
        {
            return View(form);
        }

        var result = await _rules.UpdateAsync(id, new RuleUpdateInput(form.Name!, form.Description!, form.ParametersJson!, form.ParsedWeight!.Value, form.IsEnabled), cancellationToken);
        switch (result)
        {
            case AdminResult.Success:
                TempData["Success"] = $"Rule '{rule.Code}' saved.";
                return RedirectToAction(nameof(Index));
            case AdminResult.NotFound:
                return NotFound();
            default:
                ModelState.AddModelError(string.Empty, SaveFailedMessage);
                return View(form);
        }
    }

    [HttpPost("{id:int}/Enable")]
    public Task<IActionResult> Enable(int id, CancellationToken cancellationToken) => SetEnabledAsync(id, true, cancellationToken);

    [HttpPost("{id:int}/Disable")]
    public Task<IActionResult> Disable(int id, CancellationToken cancellationToken) => SetEnabledAsync(id, false, cancellationToken);

    [HttpPost("{id:int}/Delete")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var rule = await _rules.GetAsync(id, cancellationToken);
        if (rule is null)
        {
            return NotFound();
        }

        var result = await _rules.DeleteAsync(id, cancellationToken);
        switch (result)
        {
            case AdminResult.Success:
                TempData["Success"] = $"Rule '{rule.Code}' deleted.";
                break;
            case AdminResult.InUse:
                var noun = rule.FlagCount == 1 ? "flag" : "flags";
                TempData["Error"] = $"Rule '{rule.Code}' has {rule.FlagCount} recorded {noun} and cannot be deleted. Disable it instead.";
                break;
            case AdminResult.NotFound:
                return NotFound();
            default:
                TempData["Error"] = $"Rule '{rule.Code}' could not be deleted.";
                break;
        }

        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> SetEnabledAsync(int id, bool enabled, CancellationToken cancellationToken)
    {
        var rule = await _rules.GetAsync(id, cancellationToken);
        if (rule is null)
        {
            return NotFound();
        }

        var result = await _rules.SetEnabledAsync(id, enabled, cancellationToken);
        if (result == AdminResult.NotFound)
        {
            return NotFound();
        }

        TempData["Success"] = $"Rule '{rule.Code}' {(enabled ? "enabled" : "disabled")}.";
        return RedirectToAction(nameof(Index));
    }

    private void SetFixedFields(RuleListItem rule)
    {
        ViewData["RuleId"] = rule.Id;
        ViewData["RuleCode"] = rule.Code;
        ViewData["RuleType"] = rule.Type;
    }

    private void ValidateCommon(RuleFormModel form)
    {
        if (form.ParsedWeight is not (>= IRuleAdminService.MinWeight and <= IRuleAdminService.MaxWeight))
        {
            ModelState.AddModelError(nameof(form.Weight), WeightMessage);
        }
    }

    private void ValidateParameters(RuleFormModel form, FraudRuleType type)
    {
        if (ModelState.TryGetValue(nameof(form.ParametersJson), out var entry) && entry.Errors.Count > 0)
        {
            return;
        }

        if (!Enum.IsDefined(type))
        {
            ModelState.AddModelError(nameof(form.Type), "Choose a rule type.");
            return;
        }

        foreach (var error in RuleParametersValidator.Validate(type, form.ParametersJson).Errors)
        {
            ModelState.AddModelError(nameof(form.ParametersJson), error);
        }
    }
}
