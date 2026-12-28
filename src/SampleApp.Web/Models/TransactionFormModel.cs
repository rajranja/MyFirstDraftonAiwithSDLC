using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using SampleApp.Core.Transactions;

namespace SampleApp.Web.Models;

/// <summary>
/// The manual-entry form. Amount and date are bound as text so the messages stay friendly;
/// <see cref="ToCommand"/> parses them and adds the rules that need the clock or the category list.
/// </summary>
public sealed class TransactionFormModel
{
    private const decimal MaxAmount = 1_000_000_000_000m;

    [Required(ErrorMessage = "Enter the account id.")]
    [StringLength(50, ErrorMessage = "Account id is too long (maximum 50 characters).")]
    public string? AccountId { get; set; }

    [StringLength(200, ErrorMessage = "Counterparty is too long (maximum 200 characters).")]
    public string? CounterpartyName { get; set; }

    [Required(ErrorMessage = "Choose a category.")]
    public int? CategoryId { get; set; }

    [Required(ErrorMessage = "Enter the amount.")]
    public string? Amount { get; set; }

    [Required(ErrorMessage = "Enter the currency.")]
    [RegularExpression("^[A-Za-z]{3}$", ErrorMessage = "Currency must be a three-letter code, for example USD.")]
    public string? Currency { get; set; } = "USD";

    [Required(ErrorMessage = "Enter the transaction date and time.")]
    public string? TransactionDate { get; set; }

    [Required(ErrorMessage = "Enter the location.")]
    [StringLength(100, ErrorMessage = "Location is too long (maximum 100 characters).")]
    public string? Location { get; set; }

    [Required(ErrorMessage = "Choose a channel.")]
    public string? Channel { get; set; }

    /// <summary>Options for the category drop-down. Filled by the controller, never bound from the request.</summary>
    [BindNever]
    public IReadOnlyList<SelectListItem> Categories { get; set; } = Array.Empty<SelectListItem>();

    public IReadOnlyList<SelectListItem> Channels { get; } =
        TransactionChannels.All.Select(c => new SelectListItem(c, c)).ToList();

    /// <summary>Adds the remaining validation errors to <paramref name="modelState"/> and returns the command when the form is valid.</summary>
    public NewTransaction? ToCommand(DateTime nowUtc, IReadOnlyCollection<int> activeCategoryIds, ModelStateDictionary modelState)
    {
        long amountMinor = 0;
        if (IsClean(modelState, nameof(Amount)))
        {
            if (!decimal.TryParse(Amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
            {
                modelState.AddModelError(nameof(Amount), "Enter a valid amount.");
            }
            else if (amount <= 0)
            {
                modelState.AddModelError(nameof(Amount), "Amount must be greater than zero.");
            }
            else if (amount > MaxAmount)
            {
                modelState.AddModelError(nameof(Amount), "Amount is too large.");
            }
            else if (!Money.TryToMinor(amount, out amountMinor))
            {
                modelState.AddModelError(nameof(Amount), "Amount can have at most two decimal places.");
            }
        }

        var when = default(DateTime);
        if (IsClean(modelState, nameof(TransactionDate)))
        {
            if (!DateTime.TryParse(TransactionDate, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out when))
            {
                modelState.AddModelError(nameof(TransactionDate), "Enter a valid date and time.");
            }
            else if (when > nowUtc)
            {
                modelState.AddModelError(nameof(TransactionDate), "The transaction date cannot be in the future.");
            }
        }

        if (IsClean(modelState, nameof(CategoryId)) && (CategoryId is null || !activeCategoryIds.Contains(CategoryId.Value)))
        {
            modelState.AddModelError(nameof(CategoryId), "Choose a valid, active category.");
        }

        if (IsClean(modelState, nameof(Channel)) && !TransactionChannels.IsValid(Channel))
        {
            modelState.AddModelError(nameof(Channel), "Choose a channel.");
        }

        if (!modelState.IsValid)
        {
            return null;
        }

        return new NewTransaction(
            AccountId!.Trim(),
            string.IsNullOrWhiteSpace(CounterpartyName) ? null : CounterpartyName.Trim(),
            CategoryId!.Value,
            amountMinor,
            Currency!.Trim().ToUpperInvariant(),
            DateTime.SpecifyKind(when, DateTimeKind.Utc),
            Location!.Trim(),
            Channel!);
    }

    private static bool IsClean(ModelStateDictionary modelState, string key) =>
        modelState.TryGetValue(key, out var entry) is false || entry!.Errors.Count == 0;
}
