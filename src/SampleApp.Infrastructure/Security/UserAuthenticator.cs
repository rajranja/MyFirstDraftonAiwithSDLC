using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SampleApp.Core.Domain;
using SampleApp.Core.Security;
using SampleApp.Infrastructure.Data;

namespace SampleApp.Infrastructure.Security;

/// <summary>
/// Verifies a user name and password. Every failure (unknown user, wrong password, inactive, locked) returns the same
/// result, and a password check always runs so response time does not reveal whether the user exists.
/// </summary>
public sealed class UserAuthenticator : IUserAuthenticator
{
    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _hasher;
    private readonly LoginPolicyOptions _policy;
    private readonly TimeProvider _time;
    private static readonly User DecoyUser = new() { UserName = "decoy" };

    // Hashed once per process (hashing is deliberately slow), then only verified against.
    private static readonly Lazy<string> DecoyHash = new(
        () => new PasswordHasher<User>().HashPassword(DecoyUser, Guid.NewGuid().ToString("N")));

    public UserAuthenticator(AppDbContext db, IPasswordHasher<User> hasher, IOptions<LoginPolicyOptions> policy, TimeProvider time)
    {
        _db = db;
        _hasher = hasher;
        _policy = policy.Value;
        _time = time;
    }

    public async Task<AuthenticationResult> AuthenticateAsync(string userName, string password, CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var user = string.IsNullOrWhiteSpace(userName)
            ? null
            : await _db.Users.SingleOrDefaultAsync(u => u.UserName == userName, cancellationToken); // NOCASE collation

        if (user is null)
        {
            _hasher.VerifyHashedPassword(DecoyUser, DecoyHash.Value, password ?? string.Empty);
            return AuthenticationResult.Failed;
        }

        var verified = _hasher.VerifyHashedPassword(user, user.PasswordHash, password ?? string.Empty) != PasswordVerificationResult.Failed;

        if (user.LockoutEndUtc is { } lockoutEnd && lockoutEnd > now)
        {
            return AuthenticationResult.Failed;
        }

        if (!verified)
        {
            await RecordFailureAsync(user, now, cancellationToken);
            return AuthenticationResult.Failed;
        }

        if (!user.IsActive)
        {
            return AuthenticationResult.Failed;
        }

        if (user.FailedLoginCount != 0 || user.LockoutEndUtc is not null)
        {
            user.FailedLoginCount = 0;
            user.LockoutEndUtc = null;
            await _db.SaveChangesAsync(cancellationToken);
        }

        return AuthenticationResult.Success(new AuthenticatedUser(user.Id, user.UserName, user.DisplayName, user.Role));
    }

    private async Task RecordFailureAsync(User user, DateTime now, CancellationToken cancellationToken)
    {
        user.FailedLoginCount++;
        if (user.FailedLoginCount >= _policy.MaxFailedAttempts)
        {
            user.LockoutEndUtc = now.AddMinutes(_policy.LockoutMinutes);
            user.FailedLoginCount = 0;
        }

        await _db.SaveChangesAsync(cancellationToken);
    }
}
