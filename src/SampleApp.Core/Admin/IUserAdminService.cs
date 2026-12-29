namespace SampleApp.Core.Admin;

public interface IUserAdminService
{
    Task<IReadOnlyList<UserListItem>> ListAsync(CancellationToken cancellationToken);

    Task<UserListItem?> GetAsync(int id, CancellationToken cancellationToken);

    /// <summary>User names are unique ignoring case; a duplicate returns <see cref="AdminResult.Duplicate"/>.</summary>
    Task<AdminOutcome> CreateAsync(UserCreateInput input, CancellationToken cancellationToken);

    /// <summary>
    /// <see cref="AdminResult.OwnAccount"/> if the acting admin deactivates themselves;
    /// <see cref="AdminResult.LastActiveAdmin"/> if the change would leave no active Admin.
    /// Setting a password also clears any sign-in lockout.
    /// </summary>
    Task<AdminResult> UpdateAsync(int id, UserUpdateInput input, int actingUserId, CancellationToken cancellationToken);

    /// <summary>Refused for the acting admin, for the last active Admin, and (<see cref="AdminResult.InUse"/>) for a user with recorded activity.</summary>
    Task<AdminResult> DeleteAsync(int id, int actingUserId, CancellationToken cancellationToken);
}
