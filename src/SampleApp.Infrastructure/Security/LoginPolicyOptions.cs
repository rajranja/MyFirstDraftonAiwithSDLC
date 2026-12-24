namespace SampleApp.Infrastructure.Security;

/// <summary>Bound from the <c>LoginPolicy</c> section of appsettings.json.</summary>
public sealed class LoginPolicyOptions
{
    public const string SectionName = "LoginPolicy";

    /// <summary>Consecutive failed sign-ins that lock the account.</summary>
    public int MaxFailedAttempts { get; set; } = 5;

    public int LockoutMinutes { get; set; } = 15;
}
