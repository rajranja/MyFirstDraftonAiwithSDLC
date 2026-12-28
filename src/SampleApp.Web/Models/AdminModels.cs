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
