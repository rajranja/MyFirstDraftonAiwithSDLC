using System.ComponentModel.DataAnnotations;
using SampleApp.Core.Admin;

namespace SampleApp.Web.Models;

public sealed class CategoryFormModel
{
    [Required(ErrorMessage = "Enter a name.")]
    [StringLength(ICategoryAdminService.MaxNameLength, ErrorMessage = "Name is too long (maximum 100 characters).")]
    public string? Name { get; set; }

    [StringLength(ICategoryAdminService.MaxDescriptionLength, ErrorMessage = "Description is too long (maximum 500 characters).")]
    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public CategoryInput ToInput() => new(Name ?? string.Empty, Description, IsActive);
}

public sealed record SettingsViewModel(
    IReadOnlyList<SettingItem> Items,
    IReadOnlyDictionary<string, string> Values,
    IReadOnlyDictionary<string, string> Errors);

public sealed class RuleFormModel
{
    [Required(ErrorMessage = "Enter a code.")]
    public string? Code { get; set; }

    [Required(ErrorMessage = "Enter a name.")]
    [StringLength(IRuleAdminService.MaxNameLength, ErrorMessage = "Name is too long (maximum 200 characters).")]
    public string? Name { get; set; }

    [Required(ErrorMessage = "Enter a description.")]
    [StringLength(IRuleAdminService.MaxDescriptionLength, ErrorMessage = "Description is too long (maximum 1000 characters).")]
    public string? Description { get; set; }

    [Required(ErrorMessage = "Choose a rule type.")]
    public SampleApp.Core.Domain.FraudRuleType? Type { get; set; }

    [Required(ErrorMessage = "Enter the parameters as JSON.")]
    public string? ParametersJson { get; set; }

    /// <summary>Bound as text so a non-numeric value gives our message instead of a framework one.</summary>
    public string? Weight { get; set; }

    public bool IsEnabled { get; set; } = true;

    public int? ParsedWeight =>
        int.TryParse(Weight?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var weight) ? weight : null;
}
