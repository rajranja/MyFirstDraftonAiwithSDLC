using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SampleApp.Core.Admin;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;

namespace SampleApp.Infrastructure.Admin;

public sealed class UserAdminService : IUserAdminService
{
    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _hasher;
    private readonly TimeProvider _time;
    private readonly ILogger<UserAdminService> _logger;

    public UserAdminService(AppDbContext db, IPasswordHasher<User> hasher, TimeProvider time, ILogger<UserAdminService> logger)
    {
        _db = db;
        _hasher = hasher;
        _time = time;
        _logger = logger;
    }

    public async Task<IReadOnlyList<UserListItem>> ListAsync(CancellationToken cancellationToken) =>
        await _db.Users.AsNoTracking()
            .OrderBy(u => u.UserName)
            .Select(u => new UserListItem(u.Id, u.UserName, u.DisplayName, u.Role, u.IsActive, u.CreatedUtc, u.LockoutEndUtc))
            .ToListAsync(cancellationToken);

    public Task<UserListItem?> GetAsync(int id, CancellationToken cancellationToken) =>
        _db.Users.AsNoTracking()
            .Where(u => u.Id == id)
            .Select(u => new UserListItem(u.Id, u.UserName, u.DisplayName, u.Role, u.IsActive, u.CreatedUtc, u.LockoutEndUtc))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<AdminOutcome> CreateAsync(UserCreateInput input, CancellationToken cancellationToken)
    {
        var userName = input.UserName?.Trim() ?? string.Empty;
        if (!UserInputRules.IsValidUserName(userName)
            || !UserInputRules.IsValidDisplayName(input.DisplayName)
            || !UserInputRules.IsValidPassword(input.Password)
            || !Enum.IsDefined(input.Role))
        {
            return new AdminOutcome(AdminResult.InvalidInput);
        }

        // The UserName column is NOCASE, so this comparison ignores case.
        if (await _db.Users.AnyAsync(u => u.UserName == userName, cancellationToken))
        {
            return new AdminOutcome(AdminResult.Duplicate);
        }

        var user = new User
        {
            UserName = userName,
            DisplayName = input.DisplayName.Trim(),
            Role = input.Role,
            IsActive = input.IsActive,
            CreatedUtc = _time.GetUtcNow().UtcDateTime,
        };
        user.PasswordHash = _hasher.HashPassword(user, input.Password);
        _db.Users.Add(user);
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("User {UserId} created with role {Role}", user.Id, user.Role);
        return new AdminOutcome(AdminResult.Success, user.Id);
    }

    public async Task<AdminResult> UpdateAsync(int id, UserUpdateInput input, int actingUserId, CancellationToken cancellationToken)
    {
        var user = await _db.Users.SingleOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (user is null)
        {
            return AdminResult.NotFound;
        }

        var newPassword = string.IsNullOrWhiteSpace(input.NewPassword) ? null : input.NewPassword;
        if (!UserInputRules.IsValidDisplayName(input.DisplayName)
            || !Enum.IsDefined(input.Role)
            || (newPassword is not null && !UserInputRules.IsValidPassword(newPassword)))
        {
            return AdminResult.InvalidInput;
        }

        if (id == actingUserId && !input.IsActive)
        {
            return AdminResult.OwnAccount;
        }

        var staysActiveAdmin = input.Role == UserRole.Admin && input.IsActive;
        if (user is { Role: UserRole.Admin, IsActive: true } && !staysActiveAdmin && !await HasOtherActiveAdminAsync(id, cancellationToken))
        {
            return AdminResult.LastActiveAdmin;
        }

        user.DisplayName = input.DisplayName.Trim();
        user.Role = input.Role;
        user.IsActive = input.IsActive;
        if (newPassword is not null)
        {
            user.PasswordHash = _hasher.HashPassword(user, newPassword);
            user.FailedLoginCount = 0;
            user.LockoutEndUtc = null;
        }

        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("User {UserId} updated (password changed: {PasswordChanged})", id, newPassword is not null);
        return AdminResult.Success;
    }

    public async Task<AdminResult> DeleteAsync(int id, int actingUserId, CancellationToken cancellationToken)
    {
        var user = await _db.Users.SingleOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (user is null)
        {
            return AdminResult.NotFound;
        }

        if (id == actingUserId)
        {
            return AdminResult.OwnAccount;
        }

        if (user is { Role: UserRole.Admin, IsActive: true } && !await HasOtherActiveAdminAsync(id, cancellationToken))
        {
            return AdminResult.LastActiveAdmin;
        }

        var hasActivity = await _db.Transactions.AnyAsync(t => t.CreatedByUserId == id, cancellationToken)
            || await _db.UploadBatches.AnyAsync(b => b.UploadedByUserId == id, cancellationToken)
            || await _db.Notes.AnyAsync(n => n.AuthorUserId == id, cancellationToken)
            || await _db.StatusChanges.AnyAsync(c => c.ChangedByUserId == id, cancellationToken);
        if (hasActivity)
        {
            return AdminResult.InUse;
        }

        _db.Users.Remove(user);
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("User {UserId} deleted", id);
        return AdminResult.Success;
    }

    private Task<bool> HasOtherActiveAdminAsync(int id, CancellationToken cancellationToken) =>
        _db.Users.AnyAsync(u => u.Id != id && u.Role == UserRole.Admin && u.IsActive, cancellationToken);
}
