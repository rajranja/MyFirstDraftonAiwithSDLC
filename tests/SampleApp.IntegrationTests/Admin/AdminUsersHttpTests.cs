using System.Net;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Admin;

public sealed class AdminUsersHttpTests : IClassFixture<AuthAppFactory>
{
    private const string NewPassword = "Brand-New-Passw0rd";

    private readonly AuthAppFactory _factory;

    public AdminUsersHttpTests(AuthAppFactory factory) => _factory = factory;

    private static string NewName() => $"web{Guid.NewGuid():N}"[..16];

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<int> IdOfAsync(string userName) => WithDbAsync(db => db.Users.Where(u => u.UserName == userName).Select(u => u.Id).SingleAsync());

    private Task<User?> FindAsync(int id) => WithDbAsync(db => db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id));

    private async Task<int> SeedUserAsync(UserRole role = UserRole.FraudAnalyst, bool active = true) =>
        await IdOfAsync(await _factory.CreateUserAsync(role, active));

    /// <summary>A fresh Admin (never the shared seeded one, which other tests rely on) signed in over HTTPS.</summary>
    private async Task<(HttpClient Client, string UserName, int Id)> AdminAsync()
    {
        var name = await _factory.CreateUserAsync(UserRole.Admin);
        return (await _factory.SignedInAsync(name), name, await IdOfAsync(name));
    }

    private async Task<bool> CanSignInAsync(string userName, string password)
    {
        using var client = _factory.CreateHttpsClient();
        var response = await client.PostLoginAsync(userName, password);
        return response.StatusCode == HttpStatusCode.Redirect;
    }

    private static Dictionary<string, string> CreateForm(string? name = null, string password = NewPassword) => new()
    {
        ["UserName"] = name ?? NewName(),
        ["DisplayName"] = "Sam Smith",
        ["Role"] = "Auditor",
        ["Password"] = password,
        ["IsActive"] = "true",
    };

    // ---- access ----
    [Theory]
    [InlineData("/Admin/Users")]
    [InlineData("/Admin/Users/Create")]
    [InlineData("/Admin/Users/1/Edit")]
    public async Task Get_Anonymous_RedirectsToSignIn(string path)
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, path));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.PathOf().Should().Be("/Account/Login");
    }

    [Theory]
    [InlineData("analyst")]
    [InlineData("auditor")]
    public async Task NonAdmin_IsDeniedOnEveryRoute_AndChangesNothing(string user)
    {
        var id = await SeedUserAsync();
        var name = NewName();
        using var client = await _factory.SignedInAsync(user);

        foreach (var path in new[] { "/Admin/Users", "/Admin/Users/Create", $"/Admin/Users/{id}/Edit" })
        {
            (await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, path))).IsAccessDenied().Should().BeTrue(path);
        }

        var create = await client.PostFormAsync("/Admin/Users/Create", CreateForm(name));
        var edit = await client.PostFormAsync($"/Admin/Users/{id}/Edit", new() { ["DisplayName"] = "Hacked", ["Role"] = "Admin", ["IsActive"] = "true" });
        var delete = await client.PostFormAsync($"/Admin/Users/{id}/Delete");

        new[] { create, edit, delete }.Should().OnlyContain(r => r.IsAccessDenied());
        (await WithDbAsync(db => db.Users.AnyAsync(u => u.UserName == name))).Should().BeFalse();
        var saved = (await FindAsync(id))!;
        (saved.DisplayName, saved.Role).Should().Be(("Temp User", UserRole.FraudAnalyst));
    }

    // ---- list ----
    [Fact]
    public async Task Index_ListsUsersWithRoleAndStatus_AndNoPasswordHashes()
    {
        var (client, _, _) = await AdminAsync();
        using var _ = client;
        var inactive = await _factory.CreateUserAsync(UserRole.Auditor, active: false);
        var hash = await WithDbAsync(db => db.Users.Where(u => u.UserName == inactive).Select(u => u.PasswordHash).SingleAsync());

        var html = await client.GetStringAsync("/Admin/Users");

        html.Should().Contain(inactive).And.Contain("Auditor").And.Contain("Inactive").And.Contain("New user");
        html.Should().NotContain(hash);
    }

    [Fact]
    public async Task Index_OwnRowHasNoDeleteButton_OthersDo()
    {
        var (client, _, ownId) = await AdminAsync();
        using var _ = client;
        var otherId = await SeedUserAsync();

        var html = await client.GetStringAsync("/Admin/Users");

        html.Should().Contain($"data-delete-url=\"/Admin/Users/{otherId}/Delete\"").And.Contain("data-bs-target=\"#deleteConfirmModal\"");
        html.Should().NotContain($"data-delete-url=\"/Admin/Users/{ownId}/Delete\"");
    }

    // ---- create ----
    [Fact]
    public async Task Get_Create_ShowsFields_WithPasswordMaskedAndNoValueEchoed()
    {
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var html = await client.GetStringAsync("/Admin/Users/Create");

        foreach (var field in new[] { "UserName", "DisplayName", "Role", "Password", "IsActive", "__RequestVerificationToken" })
        {
            html.Should().Contain($"name=\"{field}\"");
        }

        html.Should().Contain("type=\"password\"").And.Contain("autocomplete=\"new-password\"");
        foreach (var role in new[] { "Admin", "Fraud analyst", "Auditor" })
        {
            html.Should().Contain(role);
        }
    }

    [Fact]
    public async Task Post_Create_Valid_SavesUserWhoCanThenSignIn()
    {
        var name = NewName();
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var response = await client.PostFormAsync("/Admin/Users/Create", CreateForm(name), "/Admin/Users/Create");
        var html = await client.GetStringAsync(response.PathOf());

        response.PathOf().Should().Be("/Admin/Users");
        html.Should().Contain($"User &#x27;{name}&#x27; created.");
        var saved = await WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.UserName == name));
        (saved.DisplayName, saved.Role, saved.IsActive).Should().Be(("Sam Smith", UserRole.Auditor, true));
        (await CanSignInAsync(name, NewPassword)).Should().BeTrue();
    }

    [Fact]
    public async Task Post_Create_BlankFields_ShowsMessagesAndSavesNothing()
    {
        var (client, _, _) = await AdminAsync();
        using var _ = client;
        var form = new Dictionary<string, string> { ["UserName"] = "", ["DisplayName"] = "", ["Role"] = "", ["Password"] = "" };

        var response = await client.PostFormAsync("/Admin/Users/Create", form, "/Admin/Users/Create");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Enter a user name.").And.Contain("Enter a display name.").And.Contain("Choose a role.").And.Contain("Enter a password.");
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("has space")]
    [InlineData("semi;colon")]
    public async Task Post_Create_InvalidUserName_IsRejectedWithMessage(string name)
    {
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var response = await client.PostFormAsync("/Admin/Users/Create", CreateForm(name), "/Admin/Users/Create");
        var html = await response.Content.ReadAsStringAsync();

        html.Should().Contain("User name must be 3 to 50 characters: letters, digits, dots, underscores and hyphens.");
        (await WithDbAsync(db => db.Users.AnyAsync(u => u.UserName == name))).Should().BeFalse();
    }

    [Fact]
    public async Task Post_Create_DuplicateUserNameIgnoringCase_IsRejectedWithMessage()
    {
        var existing = await _factory.CreateUserAsync();
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var response = await client.PostFormAsync("/Admin/Users/Create", CreateForm(existing.ToUpperInvariant()), "/Admin/Users/Create");
        var html = await response.Content.ReadAsStringAsync();

        html.Should().Contain("A user with this name already exists.");
        (await WithDbAsync(db => db.Users.CountAsync(u => u.UserName == existing))).Should().Be(1);
    }

    [Fact]
    public async Task Post_Create_ShortPassword_IsRejectedAndNeverEchoedBack()
    {
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var response = await client.PostFormAsync("/Admin/Users/Create", CreateForm(password: "short7!"), "/Admin/Users/Create");
        var html = await response.Content.ReadAsStringAsync();

        html.Should().Contain("Password must be 8 to 128 characters.");
        html.Should().NotContain("short7!");
    }

    [Fact]
    public async Task Post_Create_UndefinedRole_IsRejected()
    {
        var form = CreateForm();
        form["Role"] = "99";
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var response = await client.PostFormAsync("/Admin/Users/Create", form, "/Admin/Users/Create");
        var html = await response.Content.ReadAsStringAsync();

        html.Should().Contain("Choose a role.");
        (await WithDbAsync(db => db.Users.AnyAsync(u => u.UserName == form["UserName"]))).Should().BeFalse();
    }

    [Fact]
    public async Task Post_Create_WithoutAntiforgeryToken_IsRejected()
    {
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var response = await client.PostAsync("/Admin/Users/Create", new FormUrlEncodedContent(CreateForm()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- edit ----
    [Fact]
    public async Task Get_Edit_ShowsUserNameReadOnly_AndNoPasswordOrHash()
    {
        var name = await _factory.CreateUserAsync();
        var id = await IdOfAsync(name);
        var hash = (await FindAsync(id))!.PasswordHash;
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var html = await client.GetStringAsync($"/Admin/Users/{id}/Edit");

        html.Should().Contain(name).And.Contain("name=\"DisplayName\"").And.Contain("name=\"Role\"").And.Contain("name=\"Password\"");
        html.Should().NotContain("name=\"UserName\"").And.NotContain(hash).And.NotContain(AuthAppFactory.Password);
    }

    [Fact]
    public async Task Get_Edit_UnknownUser_Returns404()
    {
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var response = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, "/Admin/Users/999999/Edit"));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Post_Edit_Valid_SavesChangesIgnoresPostedUserName_AndBlankPasswordKeepsOld()
    {
        var name = await _factory.CreateUserAsync();
        var id = await IdOfAsync(name);
        var (client, _, _) = await AdminAsync();
        using var _ = client;
        var form = new Dictionary<string, string> { ["UserName"] = "hijacked", ["DisplayName"] = "Renamed", ["Role"] = "Auditor", ["Password"] = "", ["IsActive"] = "true" };

        var response = await client.PostFormAsync($"/Admin/Users/{id}/Edit", form, $"/Admin/Users/{id}/Edit");
        var html = await client.GetStringAsync(response.PathOf());

        response.PathOf().Should().Be("/Admin/Users");
        html.Should().Contain($"User &#x27;{name}&#x27; saved.");
        var saved = (await FindAsync(id))!;
        (saved.UserName, saved.DisplayName, saved.Role).Should().Be((name, "Renamed", UserRole.Auditor));
        (await CanSignInAsync(name, AuthAppFactory.Password)).Should().BeTrue();
    }

    [Fact]
    public async Task Post_Edit_NewPassword_ReplacesOldOne()
    {
        var name = await _factory.CreateUserAsync();
        var id = await IdOfAsync(name);
        var (client, _, _) = await AdminAsync();
        using var _ = client;
        var form = new Dictionary<string, string> { ["DisplayName"] = "Temp User", ["Role"] = "FraudAnalyst", ["Password"] = NewPassword, ["IsActive"] = "true" };

        await client.PostFormAsync($"/Admin/Users/{id}/Edit", form, $"/Admin/Users/{id}/Edit");

        (await CanSignInAsync(name, NewPassword)).Should().BeTrue();
        (await CanSignInAsync(name, AuthAppFactory.Password)).Should().BeFalse();
    }

    [Fact]
    public async Task Post_Edit_ShortNewPassword_ReShowsFormAndChangesNothing()
    {
        var name = await _factory.CreateUserAsync();
        var id = await IdOfAsync(name);
        var (client, _, _) = await AdminAsync();
        using var _ = client;
        var form = new Dictionary<string, string> { ["DisplayName"] = "Renamed", ["Role"] = "Auditor", ["Password"] = "tiny", ["IsActive"] = "true" };

        var response = await client.PostFormAsync($"/Admin/Users/{id}/Edit", form, $"/Admin/Users/{id}/Edit");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Password must be 8 to 128 characters.").And.Contain(name);
        html.Should().NotContain("tiny");
        (await FindAsync(id))!.DisplayName.Should().Be("Temp User");
    }

    [Fact]
    public async Task Post_Edit_DeactivateOtherUser_Works()
    {
        var id = await SeedUserAsync();
        var (client, _, _) = await AdminAsync();
        using var _ = client;
        var form = new Dictionary<string, string> { ["DisplayName"] = "Temp User", ["Role"] = "FraudAnalyst", ["IsActive"] = "false" };

        await client.PostFormAsync($"/Admin/Users/{id}/Edit", form, $"/Admin/Users/{id}/Edit");

        (await FindAsync(id))!.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Post_Edit_OwnAccountDeactivate_IsRefusedWithMessage()
    {
        var (client, _, id) = await AdminAsync();
        using var _ = client;
        var form = new Dictionary<string, string> { ["DisplayName"] = "Temp User", ["Role"] = "Admin", ["IsActive"] = "false" };

        var response = await client.PostFormAsync($"/Admin/Users/{id}/Edit", form, $"/Admin/Users/{id}/Edit");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("You cannot deactivate your own account.");
        (await FindAsync(id))!.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task Post_Edit_SoleAdminDemotesSelf_IsRefusedWithMessage()
    {
        var (client, name, id) = await AdminAsync();
        using var _ = client;
        await WithDbAsync(async db =>
        {
            await db.Users.Where(u => u.Role == UserRole.Admin && u.UserName != name).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false));
            return 0;
        });
        var form = new Dictionary<string, string> { ["DisplayName"] = "Temp User", ["Role"] = "Auditor", ["IsActive"] = "true" };

        var response = await client.PostFormAsync($"/Admin/Users/{id}/Edit", form, $"/Admin/Users/{id}/Edit");
        var html = await response.Content.ReadAsStringAsync();

        html.Should().Contain("At least one active administrator is required. This change would leave none.");
        (await FindAsync(id))!.Role.Should().Be(UserRole.Admin);
    }

    [Fact]
    public async Task Post_Edit_UnknownUser_Returns404()
    {
        var (client, _, _) = await AdminAsync();
        using var _ = client;
        var form = new Dictionary<string, string> { ["DisplayName"] = "n", ["Role"] = "Auditor", ["IsActive"] = "true" };

        var response = await client.PostFormAsync("/Admin/Users/999999/Edit", form);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---- delete ----
    [Fact]
    public async Task Get_Delete_IsNotAllowed()
    {
        var id = await SeedUserAsync();
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var response = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, $"/Admin/Users/{id}/Delete"));

        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        (await FindAsync(id)).Should().NotBeNull();
    }

    [Fact]
    public async Task Post_Delete_UnusedUser_RemovesIt()
    {
        var name = await _factory.CreateUserAsync();
        var id = await IdOfAsync(name);
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var response = await client.PostFormAsync($"/Admin/Users/{id}/Delete", tokenPage: "/Admin/Users");
        var html = await client.GetStringAsync(response.PathOf());

        html.Should().Contain($"User &#x27;{name}&#x27; deleted.");
        (await FindAsync(id)).Should().BeNull();
    }

    [Fact]
    public async Task Post_Delete_OwnAccount_IsRefusedWithMessage()
    {
        var (client, _, id) = await AdminAsync();
        using var _ = client;

        var response = await client.PostFormAsync($"/Admin/Users/{id}/Delete", tokenPage: "/Admin/Users");
        var html = await client.GetStringAsync(response.PathOf());

        html.Should().Contain("You cannot delete your own account.");
        (await FindAsync(id)).Should().NotBeNull();
    }

    [Fact]
    public async Task Post_Delete_UserWithActivity_IsRefusedWithAdvice()
    {
        var name = await _factory.CreateUserAsync();
        var id = await IdOfAsync(name);
        await WithDbAsync(async db =>
        {
            db.UploadBatches.Add(new UploadBatch { FileName = "a.csv", UploadedByUserId = id, UploadedUtc = DateTime.UtcNow, RowsTotal = 1, RowsAccepted = 1 });
            await db.SaveChangesAsync();
            return 0;
        });
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var response = await client.PostFormAsync($"/Admin/Users/{id}/Delete", tokenPage: "/Admin/Users");
        var html = await client.GetStringAsync(response.PathOf());

        html.Should().Contain($"User &#x27;{name}&#x27; has recorded activity and cannot be deleted. Deactivate the account instead.");
        (await FindAsync(id)).Should().NotBeNull();
    }

    [Fact]
    public async Task Post_Delete_UnknownUser_Returns404()
    {
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var response = await client.PostFormAsync("/Admin/Users/999999/Delete", tokenPage: "/Admin/Users");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Post_Delete_WithoutAntiforgeryToken_IsRejected()
    {
        var id = await SeedUserAsync();
        var (client, _, _) = await AdminAsync();
        using var _ = client;

        var response = await client.PostAsync($"/Admin/Users/{id}/Delete", new FormUrlEncodedContent(new Dictionary<string, string>()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await FindAsync(id)).Should().NotBeNull();
    }
}
