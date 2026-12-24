using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;
using SampleApp.Infrastructure.Security;
using SampleApp.IntegrationTests.Data;

namespace SampleApp.IntegrationTests.Auth;

public sealed class UserAuthenticatorTests
{
    private const string Password = "Correct-Horse-Battery-9";

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class CountingHasher : IPasswordHasher<User>
    {
        private readonly PasswordHasher<User> _inner = new();

        public int VerifyCalls { get; private set; }

        public string HashPassword(User user, string password) => _inner.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(User user, string hashedPassword, string providedPassword)
        {
            VerifyCalls++;
            return _inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }

    private static async Task<User> AddUserAsync(AppDbContext context, string name = "casey", UserRole role = UserRole.FraudAnalyst, bool active = true)
    {
        var user = SqliteTestDb.NewUser(name, role);
        user.IsActive = active;
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, Password);
        context.Users.Add(user);
        await context.SaveChangesAsync();
        return user;
    }

    private static UserAuthenticator NewAuthenticator(AppDbContext context, ManualTimeProvider? time = null, CountingHasher? hasher = null, int maxAttempts = 5, int lockoutMinutes = 15) =>
        new(context, hasher ?? new CountingHasher(), Options.Create(new LoginPolicyOptions { MaxFailedAttempts = maxAttempts, LockoutMinutes = lockoutMinutes }), time ?? new ManualTimeProvider());

    // ---- AC-A2: valid login signs in ----
    [Fact]
    public async Task Authenticate_ValidCredentials_ReturnsTheUserWithRole()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        var user = await AddUserAsync(context, "casey", UserRole.Auditor);

        var result = await NewAuthenticator(context).AuthenticateAsync("casey", Password);

        result.Succeeded.Should().BeTrue();
        result.User!.Id.Should().Be(user.Id);
        result.User.UserName.Should().Be("casey");
        result.User.Role.Should().Be(UserRole.Auditor);
    }

    [Fact]
    public async Task Authenticate_UserNameWithDifferentCase_StillSucceeds()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        await AddUserAsync(context, "casey");

        var result = await NewAuthenticator(context).AuthenticateAsync("CASEY", Password);

        result.Succeeded.Should().BeTrue();
    }

    // ---- AC-A2: failures look identical and never reveal why ----
    [Theory]
    [InlineData("casey", "wrong-password")]
    [InlineData("nobody", Password)]
    [InlineData("", Password)]
    [InlineData("casey", "")]
    public async Task Authenticate_WrongPasswordOrUnknownUserOrBlank_FailsWithoutDetail(string userName, string password)
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        await AddUserAsync(context, "casey");

        var result = await NewAuthenticator(context).AuthenticateAsync(userName, password);

        result.Succeeded.Should().BeFalse();
        result.User.Should().BeNull();
    }

    [Fact]
    public async Task Authenticate_InactiveUserWithCorrectPassword_Fails()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        await AddUserAsync(context, "casey", active: false);

        var result = await NewAuthenticator(context).AuthenticateAsync("casey", Password);

        result.Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task Authenticate_UnknownUser_StillPerformsOnePasswordVerificationToEqualiseTiming()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        await AddUserAsync(context, "casey");
        var hasher = new CountingHasher();

        await NewAuthenticator(context, hasher: hasher).AuthenticateAsync("nobody", Password);

        hasher.VerifyCalls.Should().Be(1);
    }

    [Fact]
    public async Task Authenticate_InactiveUser_StillPerformsOnePasswordVerification()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        await AddUserAsync(context, "casey", active: false);
        var hasher = new CountingHasher();

        await NewAuthenticator(context, hasher: hasher).AuthenticateAsync("casey", Password);

        hasher.VerifyCalls.Should().Be(1);
    }

    // ---- lockout ----
    [Fact]
    public async Task Authenticate_TooManyFailures_LocksTheAccountEvenForTheRightPassword()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        await AddUserAsync(context, "casey");
        var authenticator = NewAuthenticator(context, maxAttempts: 3);

        for (var i = 0; i < 3; i++)
        {
            (await authenticator.AuthenticateAsync("casey", "wrong")).Succeeded.Should().BeFalse();
        }

        (await authenticator.AuthenticateAsync("casey", Password)).Succeeded.Should().BeFalse("the account is locked");
    }

    [Fact]
    public async Task Authenticate_AfterTheLockoutPeriod_TheRightPasswordWorksAgain()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        await AddUserAsync(context, "casey");
        var time = new ManualTimeProvider();
        var authenticator = NewAuthenticator(context, time, maxAttempts: 2, lockoutMinutes: 15);
        await authenticator.AuthenticateAsync("casey", "wrong");
        await authenticator.AuthenticateAsync("casey", "wrong");

        time.Advance(TimeSpan.FromMinutes(14));
        (await authenticator.AuthenticateAsync("casey", Password)).Succeeded.Should().BeFalse("still inside the lockout window");
        time.Advance(TimeSpan.FromMinutes(2));

        (await authenticator.AuthenticateAsync("casey", Password)).Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task Authenticate_SuccessResetsTheFailureCount()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        await AddUserAsync(context, "casey");
        var authenticator = NewAuthenticator(context, maxAttempts: 3);

        await authenticator.AuthenticateAsync("casey", "wrong");
        await authenticator.AuthenticateAsync("casey", "wrong");
        (await authenticator.AuthenticateAsync("casey", Password)).Succeeded.Should().BeTrue();
        await authenticator.AuthenticateAsync("casey", "wrong");
        await authenticator.AuthenticateAsync("casey", "wrong");

        (await authenticator.AuthenticateAsync("casey", Password)).Succeeded.Should().BeTrue("two failures after a success is below the limit again");
    }

    [Fact]
    public async Task Authenticate_FailuresAgainstUnknownUsers_DoNotCreateOrChangeAnyRows()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        await AddUserAsync(context, "casey");
        var before = await context.Users.AsNoTracking().SingleAsync();

        await NewAuthenticator(context).AuthenticateAsync("nobody", "x");

        (await context.Users.CountAsync()).Should().Be(1);
        (await context.Users.AsNoTracking().SingleAsync()).FailedLoginCount.Should().Be(before.FailedLoginCount);
    }

    // ---- storage of the new columns ----
    [Fact]
    public async Task LockoutEnd_IsStoredAndReadBackAsUtc()
    {
        using var db = new SqliteTestDb();
        var when = new DateTime(2026, 5, 1, 9, 30, 0, DateTimeKind.Utc);
        int id;
        await using (var context = db.CreateContext())
        {
            var user = await AddUserAsync(context);
            user.LockoutEndUtc = when;
            user.FailedLoginCount = 4;
            await context.SaveChangesAsync();
            id = user.Id;
        }

        await using var reread = db.CreateContext();
        var read = await reread.Users.AsNoTracking().SingleAsync(u => u.Id == id);
        read.LockoutEndUtc.Should().Be(when);
        read.LockoutEndUtc!.Value.Kind.Should().Be(DateTimeKind.Utc);
        read.FailedLoginCount.Should().Be(4);
    }

    [Fact]
    public async Task LockoutEnd_WhenNeverLocked_IsNull()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        await AddUserAsync(context);

        (await context.Users.AsNoTracking().SingleAsync()).LockoutEndUtc.Should().BeNull();
    }
}
