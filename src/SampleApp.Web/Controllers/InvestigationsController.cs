using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Core.Domain;
using SampleApp.Core.Investigations;
using SampleApp.Web.Models;
using SampleApp.Web.Security;

namespace SampleApp.Web.Controllers;

/// <summary>
/// The review queue and investigation detail. Everyone with the dashboard role may read; only Fraud Analysts
/// (the <see cref="PolicyNames.Investigate"/> permission) may add notes, change status or assign.
/// </summary>
[Route("Investigations")]
public sealed class InvestigationsController : Controller
{
    private readonly IInvestigationService _investigations;
    private readonly IAuthorizationService _authorization;

    public InvestigationsController(IInvestigationService investigations, IAuthorizationService authorization)
    {
        _investigations = investigations;
        _authorization = authorization;
    }

    [HttpGet("")]
    [Authorize(Policy = PolicyNames.ViewInvestigations)]
    public async Task<IActionResult> Index(InvestigationListFilter filter, CancellationToken cancellationToken)
    {
        var result = await _investigations.ListAsync(filter.ToQuery(), cancellationToken);
        var assignees = await _investigations.GetAssigneesAsync(cancellationToken);

        var routeValues = filter.ToRouteValues();
        var pagination = new PaginationViewModel(result.Page, result.TotalPages, page =>
        {
            var values = new RouteValueDictionary(routeValues) { ["page"] = page };
            return Url.Action(nameof(Index), "Investigations", values) ?? "/Investigations";
        });

        return View(new InvestigationListViewModel(filter, result, pagination, assignees));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = PolicyNames.ViewInvestigations)]
    public Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        RenderDetailsAsync(id, noteText: null, cancellationToken);

    [HttpPost("{id:int}/Notes")]
    [Authorize(Policy = PolicyNames.Investigate)]
    public async Task<IActionResult> AddNote(int id, NoteForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return await RenderDetailsAsync(id, form.Text, cancellationToken);
        }

        var result = await _investigations.AddNoteAsync(id, form.Text!, User.GetUserId(), cancellationToken);
        switch (result)
        {
            case InvestigationActionResult.NotFound:
                return NotFound();
            case InvestigationActionResult.Success:
                TempData["Success"] = "Note added.";
                return RedirectToAction(nameof(Details), new { id });
            default:
                ModelState.AddModelError(nameof(NoteForm.Text), "Enter a note.");
                return await RenderDetailsAsync(id, form.Text, cancellationToken);
        }
    }

    [HttpPost("{id:int}/Status")]
    [Authorize(Policy = PolicyNames.Investigate)]
    public async Task<IActionResult> ChangeStatus(int id, StatusForm form, CancellationToken cancellationToken)
    {
        if (!TryParseStatus(form.NewStatus, out var target))
        {
            TempData["Error"] = "Choose a status.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // An unreadable "current" value is treated like a stale page: the user must reload.
        var current = TryParseStatus(form.CurrentStatus, out var parsedCurrent) ? parsedCurrent : (InvestigationStatus)0;
        var result = await _investigations.ChangeStatusAsync(id, current, target, User.GetUserId(), cancellationToken);
        switch (result)
        {
            case InvestigationActionResult.NotFound:
                return NotFound();
            case InvestigationActionResult.Success:
                TempData["Success"] = $"Status changed to {InvestigationStatusText.Label(target)}.";
                break;
            case InvestigationActionResult.StaleStatus:
                TempData["Error"] = "This investigation was changed by someone else. The page now shows the latest status; try again if you still want to change it.";
                break;
            default:
                TempData["Error"] = $"That status change is not allowed from {InvestigationStatusText.Label(current)}.";
                break;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:int}/Assign")]
    [Authorize(Policy = PolicyNames.Investigate)]
    public async Task<IActionResult> Assign(int id, CancellationToken cancellationToken)
    {
        var result = await _investigations.AssignToAsync(id, User.GetUserId(), cancellationToken);
        if (result == InvestigationActionResult.NotFound)
        {
            return NotFound();
        }

        TempData["Success"] = "Investigation assigned to you.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:int}/Release")]
    [Authorize(Policy = PolicyNames.Investigate)]
    public async Task<IActionResult> Release(int id, CancellationToken cancellationToken)
    {
        var result = await _investigations.ReleaseAsync(id, User.GetUserId(), cancellationToken);
        switch (result)
        {
            case InvestigationActionResult.NotFound:
                return NotFound();
            case InvestigationActionResult.Success:
                TempData["Success"] = "Investigation released.";
                break;
            default:
                TempData["Error"] = "This investigation is not assigned to you, so you cannot release it.";
                break;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<IActionResult> RenderDetailsAsync(int id, string? noteText, CancellationToken cancellationToken)
    {
        var detail = await _investigations.GetAsync(id, cancellationToken);
        if (detail is null)
        {
            return NotFound();
        }

        var canInvestigate = (await _authorization.AuthorizeAsync(User, PolicyNames.Investigate)).Succeeded;
        var currentUserId = User.Identity?.IsAuthenticated == true ? User.GetUserId() : 0;
        return View("Details", new InvestigationDetailsViewModel(
            detail, canInvestigate, currentUserId, InvestigationTransitions.AllowedFrom(detail.Status), noteText));
    }

    private static bool TryParseStatus(string? value, out InvestigationStatus status) =>
        Enum.TryParse(value, ignoreCase: true, out status) && Enum.IsDefined(status);
}
