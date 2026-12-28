using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using SampleApp.Core.Domain;
using SampleApp.Core.Transactions;
using SampleApp.Web.Models;
using SampleApp.Web.Security;

namespace SampleApp.Web.Controllers;

[Route("Transactions")]
public sealed class TransactionsController : Controller
{
    private readonly ITransactionService _transactions;
    private readonly IAuthorizationService _authorization;
    private readonly TimeProvider _time;

    public TransactionsController(ITransactionService transactions, IAuthorizationService authorization, TimeProvider time)
    {
        _transactions = transactions;
        _authorization = authorization;
        _time = time;
    }

    [HttpGet("")]
    [Authorize(Policy = PolicyNames.ViewTransactions)]
    public async Task<IActionResult> Index(TransactionListFilter filter, CancellationToken cancellationToken)
    {
        var result = await _transactions.ListAsync(filter.ToQuery(), cancellationToken);
        var categories = await _transactions.GetActiveCategoriesAsync(cancellationToken);

        var routeValues = filter.ToRouteValues();
        var pagination = new PaginationViewModel(result.Page, result.TotalPages, page =>
        {
            var values = new RouteValueDictionary(routeValues) { ["page"] = page };
            return Url.Action(nameof(Index), "Transactions", values) ?? "/Transactions";
        });

        var canAdd = (await _authorization.AuthorizeAsync(User, PolicyNames.AddTransactions)).Succeeded;
        return View(new TransactionListViewModel(filter, result, pagination, categories, canAdd));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = PolicyNames.ViewTransactions)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken)
    {
        var detail = await _transactions.GetAsync(id, cancellationToken);
        if (detail is null)
        {
            return NotFound();
        }

        var canRerun = (await _authorization.AuthorizeAsync(User, PolicyNames.AddTransactions)).Succeeded;
        return View(new TransactionDetailsViewModel(detail, canRerun));
    }

    [HttpGet("Create")]
    [Authorize(Policy = PolicyNames.AddTransactions)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        // Pre-fill with "now" in UTC (to the minute, so it is never in the future).
        var now = _time.GetUtcNow().UtcDateTime;
        var form = new TransactionFormModel { TransactionDate = now.ToString("yyyy-MM-dd'T'HH:mm", System.Globalization.CultureInfo.InvariantCulture) };
        return View(await PrepareFormAsync(form, cancellationToken));
    }

    [HttpPost("Create")]
    [Authorize(Policy = PolicyNames.AddTransactions)]
    public async Task<IActionResult> Create(TransactionFormModel form, CancellationToken cancellationToken)
    {
        var categories = await _transactions.GetActiveCategoriesAsync(cancellationToken);
        var command = form.ToCommand(_time.GetUtcNow().UtcDateTime, categories.Select(c => c.Id).ToList(), ModelState);
        if (command is null)
        {
            return View(await PrepareFormAsync(form, cancellationToken));
        }

        var outcome = await _transactions.CreateAsync(command, User.GetUserId(), cancellationToken);
        if (outcome is null)
        {
            // The category was deactivated between loading the form and saving it.
            ModelState.AddModelError(nameof(form.CategoryId), "Choose a valid, active category.");
            return View(await PrepareFormAsync(form, cancellationToken));
        }

        TempData["Success"] = "Transaction saved: " + Describe(outcome);
        return RedirectToAction(nameof(Details), new { id = outcome.TransactionId });
    }

    [HttpPost("{id:int}/Rerun")]
    [Authorize(Policy = PolicyNames.AddTransactions)]
    public async Task<IActionResult> Rerun(int id, CancellationToken cancellationToken)
    {
        var outcome = await _transactions.RerunRulesAsync(id, cancellationToken);
        if (outcome is null)
        {
            return NotFound();
        }

        TempData["Success"] = "Rules re-run: " + Describe(outcome);
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<TransactionFormModel> PrepareFormAsync(TransactionFormModel form, CancellationToken cancellationToken)
    {
        var categories = await _transactions.GetActiveCategoriesAsync(cancellationToken);
        form.Categories = categories.Select(c => new SelectListItem(c.Name, c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
        return form;
    }

    private static string Describe(TransactionOutcome outcome) =>
        outcome.Level is { } level
            ? $"{level} risk (score {outcome.Score}), {outcome.FlagCount} {(outcome.FlagCount == 1 ? "rule" : "rules")} triggered."
            : "no rules were triggered.";
}
