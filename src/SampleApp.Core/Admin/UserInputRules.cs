using System.Text.RegularExpressions;

namespace SampleApp.Core.Admin;

/// <summary>Pure format rules for user input, shared by the service and the screens.</summary>
public static class UserInputRules
{
    public const int MinUserNameLength = 3;
    public const int MaxUserNameLength = 50;
    public const int MaxDisplayNameLength = 100;
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    private static readonly Regex UserNamePattern = new("^[A-Za-z0-9._-]{3,50}\\z", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public static bool IsValidUserName(string? userName) => userName is not null && UserNamePattern.IsMatch(userName);

    public static bool IsValidDisplayName(string? displayName) =>
        displayName is not null && displayName.Trim().Length is > 0 and <= MaxDisplayNameLength;

    /// <summary>Length only (8 to 128 characters). Passwords are never trimmed or altered.</summary>
    public static bool IsValidPassword(string? password) =>
        password is not null && password.Length is >= MinPasswordLength and <= MaxPasswordLength;
}
