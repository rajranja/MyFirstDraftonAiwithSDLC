namespace SampleApp.Core.Security;

/// <summary>
/// Success carries the user. Failure carries nothing on purpose, so callers cannot tell a wrong password
/// from an unknown, inactive or locked account.
/// </summary>
public sealed record AuthenticationResult(AuthenticatedUser? User)
{
    public bool Succeeded => User is not null;

    public static AuthenticationResult Failed { get; } = new((AuthenticatedUser?)null);

    public static AuthenticationResult Success(AuthenticatedUser user) => new(user);
}
