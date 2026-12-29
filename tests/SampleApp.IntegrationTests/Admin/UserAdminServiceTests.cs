using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Admin;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Admin;

public sealed class UserAdminServiceTests : IClassFixture<AuthAppFactory>
{
    private const string GoodPassword = "Str0ng-Passw0rd";

    private readonly AuthAppFactory _factory;

    public UserAdminServiceTests(AuthAppFactory factory) => _factory = factory;

    private static string NewName() => $"svc{Guid.NewGuid():N}"[..16];

    private async Task<T> WithServiceAsync<T>(Func<IUserAdminService, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IUserAdminService>());
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<User> LoadAsync(int id) => WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id));

    private async Task<int> NewUserAsync(UserRole role = UserRole.FraudAnalyst, bool active = true)
    {
        var name = await _factory.CreateUserAsync(role, active);
        return await WithDbAsync(db => db.Users.Where(u => u.UserName == name).Select(u => u.Id).SingleAsync());
    }

    /// <summary>Leaves exactly one active Admin: a fresh one. Every other admin is deactivated.</summary>
    private async Task<int> MakeSoleAdminAsync()
    {
        await WithDbAsync(async db =>
        {
            await db.Users.Where(u => u.Role == UserRole.Admin).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false));
            return 0;
        });
        return await NewUserAsync(UserRole.Admin);
    }

    private static UserCreateInput Create(string? name = null, string password = GoodPassword, UserRole role = UserRole.Auditor) =>
        new(name ?? NewName(), "Test Person", role, password, true);

    private static UserUpdateInput Update(string display = "Changed", UserRole role = UserRole.Auditor, bool active = true, string? password = null) =>
        new(display, role, active, password);

    // ---- list / get ----
    [Fact]
    public async Task List_ContainsSeededUsersOrderedByName_AndNeverExposesPasswordHashes()
    {
        var users = await WithServiceAsync(s => s.ListAsync(CancellationToken.None));

        users.Select(u => u.UserName).Should().Contain(["admin", "analyst", "auditor"]);
        users.Should().BeInAscendingOrder(u => u.UserName, StringComparer.OrdinalIgnoreCase);
        typeof(UserListItem).GetProperties().Select(p => p.Name).Should().NotContain("PasswordHash");
    }

    // ---- create ----
    [Fact]
    public async Task Create_Valid_StoresUserWithHashedPassword()
    {
        var name = NewName();

        var outcome = await WithServiceAsync(s => s.CreateAsync(new UserCreateInput(name, "  Sam Smith ", UserRole.FraudAnalyst, GoodPassword, true), CancellationToken.None));

        outcome.Result.Should().Be(AdminResult.Success);
        var saved = await LoadAsync(outcome.Id!.Value);
        (saved.UserName, saved.DisplayName, saved.Role, saved.IsActive).Should().Be((name, "Sam Smith", UserRole.FraudAnalyst, true));
        saved.PasswordHash.Should().NotBe(GoodPassword).And.NotContain(GoodPassword);
        new PasswordHasher<User>().VerifyHashedPassword(saved, saved.PasswordHash, GoodPassword).Should().NotBe(PasswordVerificationResult.Failed);
        saved.CreatedUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        (saved.FailedLoginCount, saved.LockoutEndUtc).Should().Be((0, null));
    }

    [Fact]
    public async Task Create_DuplicateUserNameIgnoringCase_IsRefused()
    {
        var name = NewName();
        await WithServiceAsync(s => s.CreateAsync(Create(name), CancellationToken.None));

        var outcome = await WithServiceAsync(s => s.CreateAsync(Create(name.ToUpperInvariant()), CancellationToken.None));

        outcome.Result.Should().Be(AdminResult.Duplicate);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("has space")]
    [InlineData("semi;colon")]
    [InlineData("")]
    public async Task Create_InvalidUserName_IsRefused(string name)
    {
        var outcome = await WithServiceAsync(s => s.CreateAsync(Create(name), CancellationToken.None));

        outcome.Result.Should().Be(AdminResult.InvalidInput);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("")]
    public async Task Create_InvalidPassword_IsRefusedAndNothingStored(string password)
    {
        var name = NewName();

        var outcome = await WithServiceAsync(s => s.CreateAsync(Create(name, password), CancellationToken.None));

        outcome.Result.Should().Be(AdminResult.InvalidInput);
        (await WithDbAsync(db => db.Users.AnyAsync(u => u.UserName == name))).Should().BeFalse();
    }

    [Fact]
    public async Task Create_BlankOrLongDisplayNameOrUndefinedRole_IsRefused()
    {
        var blank = await WithServiceAsync(s => s.CreateAsync(Create() with { DisplayName = " " }, CancellationToken.None));
        var longName = await WithServiceAsync(s => s.CreateAsync(Create() with { DisplayName = new string('n', 101) }, CancellationToken.None));
        var role = await WithServiceAsync(s => s.CreateAsync(Create() with { Role = (UserRole)99 }, CancellationToken.None));

        new[] { blank.Result, longName.Result, role.Result }.Should().AllBeEquivalentTo(AdminResult.InvalidInput);
    }

    // ---- update ----
    [Fact]
    public async Task Update_Valid_ChangesFieldsButNotUserName()
    {
        var id = await NewUserAsync();
        var acting = await NewUserAsync(UserRole.Admin);
        var before = await LoadAsync(id);

        var result = await WithServiceAsync(s => s.UpdateAsync(id, Update("New Name", UserRole.Auditor, false), acting, CancellationToken.None));

        result.Should().Be(AdminResult.Success);
        var after = await LoadAsync(id);
        (after.DisplayName, after.Role, after.IsActive, after.UserName).Should().Be(("New Name", UserRole.Auditor, false, before.UserName));
        after.PasswordHash.Should().Be(before.PasswordHash);
    }

    [Fact]
    public async Task Update_NewPassword_ReplacesHashAndClearsLockout()
    {
        var id = await NewUserAsync();
        var acting = await NewUserAsync(UserRole.Admin);
        await WithDbAsync(async db =>
        {
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.FailedLoginCount, 5)
                .SetProperty(u => u.LockoutEndUtc, DateTime.UtcNow.AddMinutes(10)));
            return 0;
        });
        var before = await LoadAsync(id);

        var result = await WithServiceAsync(s => s.UpdateAsync(id, Update(password: "Another-Passw0rd"), acting, CancellationToken.None));

        result.Should().Be(AdminResult.Success);
        var after = await LoadAsync(id);
        after.PasswordHash.Should().NotBe(before.PasswordHash);
        new PasswordHasher<User>().VerifyHashedPassword(after, after.PasswordHash, "Another-Passw0rd").Should().NotBe(PasswordVerificationResult.Failed);
        (after.FailedLoginCount, after.LockoutEndUtc).Should().Be((0, null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Update_BlankPassword_KeepsCurrentPasswordAndLockout(string? password)
    {
        var id = await NewUserAsync();
        var acting = await NewUserAsync(UserRole.Admin);
        await WithDbAsync(async db =>
        {
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.FailedLoginCount, 3));
            return 0;
        });
        var before = await LoadAsync(id);

        var result = await WithServiceAsync(s => s.UpdateAsync(id, Update(password: password), acting, CancellationToken.None));

        result.Should().Be(AdminResult.Success);
        var after = await LoadAsync(id);
        (after.PasswordHash, after.FailedLoginCount).Should().Be((before.PasswordHash, 3));
    }

    [Fact]
    public async Task Update_TooShortNewPassword_IsRefusedAndNothingChanges()
    {
        var id = await NewUserAsync();
        var acting = await NewUserAsync(UserRole.Admin);
        var before = await LoadAsync(id);

        var result = await WithServiceAsync(s => s.UpdateAsync(id, Update("Changed", UserRole.Auditor, true, "short"), acting, CancellationToken.None));

        result.Should().Be(AdminResult.InvalidInput);
        var after = await LoadAsync(id);
        (after.DisplayName, after.PasswordHash).Should().Be((before.DisplayName, before.PasswordHash));
    }

    [Fact]
    public async Task Update_InvalidDisplayNameOrRole_IsRefused()
    {
        var id = await NewUserAsync();
        var acting = await NewUserAsync(UserRole.Admin);

        var blank = await WithServiceAsync(s => s.UpdateAsync(id, Update(" "), acting, CancellationToken.None));
        var role = await WithServiceAsync(s => s.UpdateAsync(id, Update(role: (UserRole)99), acting, CancellationToken.None));

        new[] { blank, role }.Should().AllBeEquivalentTo(AdminResult.InvalidInput);
    }

    [Fact]
    public async Task Update_Unknown_IsNotFound()
    {
        var acting = await NewUserAsync(UserRole.Admin);

        var result = await WithServiceAsync(s => s.UpdateAsync(int.MaxValue, Update(), acting, CancellationToken.None));

        result.Should().Be(AdminResult.NotFound);
    }

    [Fact]
    public async Task Update_OwnAccountDeactivate_IsRefused()
    {
        var self = await NewUserAsync(UserRole.Admin);

        var result = await WithServiceAsync(s => s.UpdateAsync(self, Update(role: UserRole.Admin, active: false), self, CancellationToken.None));

        result.Should().Be(AdminResult.OwnAccount);
        (await LoadAsync(self)).IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task Update_OwnDisplayNameAndPassword_IsAllowed()
    {
        var self = await NewUserAsync(UserRole.Admin);

        var result = await WithServiceAsync(s => s.UpdateAsync(self, Update("Me Again", UserRole.Admin, true, "Fresh-Passw0rd"), self, CancellationToken.None));

        result.Should().Be(AdminResult.Success);
        (await LoadAsync(self)).DisplayName.Should().Be("Me Again");
    }

    [Fact]
    public async Task Update_SoleAdminDemotesSelf_IsRefused()
    {
        var sole = await MakeSoleAdminAsync();

        var result = await WithServiceAsync(s => s.UpdateAsync(sole, Update(role: UserRole.Auditor), sole, CancellationToken.None));

        result.Should().Be(AdminResult.LastActiveAdmin);
        (await LoadAsync(sole)).Role.Should().Be(UserRole.Admin);
    }

    [Fact]
    public async Task Update_SoleAdminChangedByAnotherAccount_IsRefusedWhenDemotedOrDeactivated()
    {
        var sole = await MakeSoleAdminAsync();
        var other = await NewUserAsync(UserRole.Auditor);

        var demote = await WithServiceAsync(s => s.UpdateAsync(sole, Update(role: UserRole.Auditor), other, CancellationToken.None));
        var deactivate = await WithServiceAsync(s => s.UpdateAsync(sole, Update(role: UserRole.Admin, active: false), other, CancellationToken.None));

        new[] { demote, deactivate }.Should().AllBeEquivalentTo(AdminResult.LastActiveAdmin);
        var saved = await LoadAsync(sole);
        (saved.Role, saved.IsActive).Should().Be((UserRole.Admin, true));
    }

    [Fact]
    public async Task Update_AdminDemotesSelfWhenAnotherActiveAdminExists_IsAllowed()
    {
        var first = await MakeSoleAdminAsync();
        await NewUserAsync(UserRole.Admin);

        var result = await WithServiceAsync(s => s.UpdateAsync(first, Update(role: UserRole.Auditor), first, CancellationToken.None));

        result.Should().Be(AdminResult.Success);
    }

    [Fact]
    public async Task Update_InactiveAdminDoesNotCountAsAnActiveAdmin()
    {
        var sole = await MakeSoleAdminAsync();
        await NewUserAsync(UserRole.Admin, active: false);

        var result = await WithServiceAsync(s => s.UpdateAsync(sole, Update(role: UserRole.Auditor), sole, CancellationToken.None));

        result.Should().Be(AdminResult.LastActiveAdmin);
    }

    [Fact]
    public async Task Update_ReactivatingAndPromotingUsers_IsAllowed()
    {
        var acting = await NewUserAsync(UserRole.Admin);
        var id = await NewUserAsync(UserRole.Auditor, active: false);

        var result = await WithServiceAsync(s => s.UpdateAsync(id, Update(role: UserRole.Admin, active: true), acting, CancellationToken.None));

        result.Should().Be(AdminResult.Success);
        var saved = await LoadAsync(id);
        (saved.Role, saved.IsActive).Should().Be((UserRole.Admin, true));
    }

    // ---- delete ----
    [Fact]
    public async Task Delete_UnusedUser_RemovesIt()
    {
        var acting = await NewUserAsync(UserRole.Admin);
        var id = await NewUserAsync();

        var result = await WithServiceAsync(s => s.DeleteAsync(id, acting, CancellationToken.None));

        result.Should().Be(AdminResult.Success);
        (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None))).Should().BeNull();
    }

    [Fact]
    public async Task Delete_Self_IsRefused()
    {
        var self = await NewUserAsync(UserRole.Admin);

        var result = await WithServiceAsync(s => s.DeleteAsync(self, self, CancellationToken.None));

        result.Should().Be(AdminResult.OwnAccount);
        (await LoadAsync(self)).Should().NotBeNull();
    }

    [Fact]
    public async Task Delete_SoleActiveAdmin_IsRefused()
    {
        var sole = await MakeSoleAdminAsync();
        var other = await NewUserAsync(UserRole.Auditor);

        var result = await WithServiceAsync(s => s.DeleteAsync(sole, other, CancellationToken.None));

        result.Should().Be(AdminResult.LastActiveAdmin);
        (await LoadAsync(sole)).Should().NotBeNull();
    }

    [Fact]
    public async Task Delete_InactiveAdminWhileAnotherActiveAdminExists_IsAllowed()
    {
        var acting = await MakeSoleAdminAsync();
        var inactive = await NewUserAsync(UserRole.Admin, active: false);

        var result = await WithServiceAsync(s => s.DeleteAsync(inactive, acting, CancellationToken.None));

        result.Should().Be(AdminResult.Success);
    }

    [Fact]
    public async Task Delete_UserWithTransaction_IsRefusedAsInUse()
    {
        var acting = await NewUserAsync(UserRole.Admin);
        var id = await NewUserAsync();
        await WithDbAsync(async db =>
        {
            db.Transactions.Add(new Transaction
            {
                AccountId = "ACC-USR",
                CategoryId = await db.Categories.Select(c => c.Id).FirstAsync(),
                AmountMinor = 100,
                Currency = "USD",
                TransactionUtc = DateTime.UtcNow.AddDays(-1),
                Location = "US",
                Channel = "Online",
                Source = TransactionSource.Manual,
                CreatedByUserId = id,
                CreatedUtc = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
            return 0;
        });

        var result = await WithServiceAsync(s => s.DeleteAsync(id, acting, CancellationToken.None));

        result.Should().Be(AdminResult.InUse);
        (await LoadAsync(id)).Should().NotBeNull();
    }

    [Fact]
    public async Task Delete_UserWithUploadBatch_IsRefusedAsInUse()
    {
        var acting = await NewUserAsync(UserRole.Admin);
        var id = await NewUserAsync();
        await WithDbAsync(async db =>
        {
            db.UploadBatches.Add(new UploadBatch { FileName = "a.csv", UploadedByUserId = id, UploadedUtc = DateTime.UtcNow, RowsTotal = 1, RowsAccepted = 1 });
            await db.SaveChangesAsync();
            return 0;
        });

        var result = await WithServiceAsync(s => s.DeleteAsync(id, acting, CancellationToken.None));

        result.Should().Be(AdminResult.InUse);
    }

    [Fact]
    public async Task Delete_Unknown_IsNotFound()
    {
        var acting = await NewUserAsync(UserRole.Admin);

        (await WithServiceAsync(s => s.DeleteAsync(int.MaxValue, acting, CancellationToken.None))).Should().Be(AdminResult.NotFound);
    }
}
