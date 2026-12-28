using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Core.Admin;
using SampleApp.Web.Models;
using SampleApp.Web.Security;

namespace SampleApp.Web.Controllers;

[Route("Admin/Categories")]
[Authorize(Policy = PolicyNames.ManageSystem)]
public sealed class AdminCategoriesController : Controller
{
    private const string DuplicateMessage = "A category with this name already exists.";

    private readonly ICategoryAdminService _categories;

    public AdminCategoriesController(ICategoryAdminService categories) => _categories = categories;

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await _categories.ListAsync(cancellationToken));

    [HttpGet("Create")]
    public IActionResult Create() => View(new CategoryFormModel());

    [HttpPost("Create")]
    public async Task<IActionResult> Create(CategoryFormModel form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(form);
        }

        var outcome = await _categories.CreateAsync(form.ToInput(), cancellationToken);
        if (outcome.Result == AdminResult.Duplicate)
        {
            ModelState.AddModelError(nameof(form.Name), DuplicateMessage);
            return View(form);
        }

        if (!outcome.Succeeded)
        {
            ModelState.AddModelError(nameof(form.Name), "The category could not be saved. Check the values and try again.");
            return View(form);
        }

        TempData["Success"] = $"Category '{form.Name!.Trim()}' created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("{id:int}/Edit")]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var category = await _categories.GetAsync(id, cancellationToken);
        if (category is null)
        {
            return NotFound();
        }

        ViewData["CategoryId"] = id;
        return View(new CategoryFormModel { Name = category.Name, Description = category.Description, IsActive = category.IsActive });
    }

    [HttpPost("{id:int}/Edit")]
    public async Task<IActionResult> Edit(int id, CategoryFormModel form, CancellationToken cancellationToken)
    {
        ViewData["CategoryId"] = id;
        if (!ModelState.IsValid)
        {
            return ReShowEdit(id, form);
        }

        var result = await _categories.UpdateAsync(id, form.ToInput(), cancellationToken);
        switch (result)
        {
            case AdminResult.NotFound:
                return NotFound();
            case AdminResult.Success:
                TempData["Success"] = $"Category '{form.Name!.Trim()}' saved.";
                return RedirectToAction(nameof(Index));
            case AdminResult.Duplicate:
                ModelState.AddModelError(nameof(form.Name), DuplicateMessage);
                break;
            default:
                ModelState.AddModelError(nameof(form.Name), "The category could not be saved. Check the values and try again.");
                break;
        }

        return ReShowEdit(id, form);
    }

    [HttpPost("{id:int}/Delete")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var category = await _categories.GetAsync(id, cancellationToken);
        if (category is null)
        {
            return NotFound();
        }

        var result = await _categories.DeleteAsync(id, cancellationToken);
        switch (result)
        {
            case AdminResult.Success:
                TempData["Success"] = $"Category '{category.Name}' deleted.";
                break;
            case AdminResult.InUse:
                var noun = category.TransactionCount == 1 ? "transaction" : "transactions";
                TempData["Error"] = $"Category '{category.Name}' is used by {category.TransactionCount} {noun} and cannot be deleted. Deactivate it instead.";
                break;
            case AdminResult.NotFound:
                return NotFound();
            default:
                TempData["Error"] = $"Category '{category.Name}' could not be deleted.";
                break;
        }

        return RedirectToAction(nameof(Index));
    }

    private IActionResult ReShowEdit(int id, CategoryFormModel form)
    {
        ViewData["CategoryId"] = id;
        return View("Edit", form);
    }
}
