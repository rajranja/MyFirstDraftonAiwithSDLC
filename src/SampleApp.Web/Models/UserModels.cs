using System.ComponentModel.DataAnnotations;
using SampleApp.Core.Domain;

namespace SampleApp.Web.Models;

public sealed class UserFormModel
{
    /// <summary>Used on create only. The user name cannot be changed afterwards, so edit ignores it.</summary>
    [Required(ErrorMessage = "Enter a user name.")]
    public string? UserName { get; set; }

    [Required(ErrorMessage = "Enter a display name.")]
    [StringLength(100, ErrorMessage = "Display name is too long (maximum 100 characters).")]
    public string? DisplayName { get; set; }

    [Required(ErrorMessage = "Choose a role.")]
    public UserRole? Role { get; set; }

    /// <summary>Required on create; on edit, blank keeps the current password. Never sent back to the browser.</summary>
    public string? Password { get; set; }

    public bool IsActive { get; set; } = true;
}

public static class UserRoleText
{
    public static string Label(UserRole role) => role switch
    {
        UserRole.Admin => "Admin",
        UserRole.FraudAnalyst => "Fraud analyst",
        UserRole.Auditor => "Auditor",
        _ => role.ToString(),
    };
}
