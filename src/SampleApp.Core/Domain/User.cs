namespace SampleApp.Core.Domain;

public sealed class User
{
    public int Id { get; set; }

    public string UserName { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public UserRole Role { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedUtc { get; set; }

    /// <summary>Consecutive failed sign-ins since the last success or lockout.</summary>
    public int FailedLoginCount { get; set; }

    /// <summary>While in the future, sign-in is refused.</summary>
    public DateTime? LockoutEndUtc { get; set; }
}
