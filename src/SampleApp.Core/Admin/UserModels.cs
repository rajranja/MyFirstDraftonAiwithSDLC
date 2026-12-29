using SampleApp.Core.Domain;

namespace SampleApp.Core.Admin;

/// <summary>What an admin supplies to create a user. The password is hashed by the service and never stored or logged as given.</summary>
public sealed record UserCreateInput(string UserName, string DisplayName, UserRole Role, string Password, bool IsActive);

/// <summary>What an admin may change. The user name is fixed after creation. A blank <see cref="NewPassword"/> keeps the current one.</summary>
public sealed record UserUpdateInput(string DisplayName, UserRole Role, bool IsActive, string? NewPassword);

public sealed record UserListItem(
    int Id,
    string UserName,
    string DisplayName,
    UserRole Role,
    bool IsActive,
    DateTime CreatedUtc,
    DateTime? LockoutEndUtc);
