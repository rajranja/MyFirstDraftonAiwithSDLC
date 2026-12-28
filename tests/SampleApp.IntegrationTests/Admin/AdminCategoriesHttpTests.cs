using System.Net;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Admin;

public sealed class AdminCategoriesHttpTests : IClassFixture<AuthAppFactory>
{
    private readonly AuthAppFactory _factory;

    public AdminCategoriesHttpTests(AuthAppFactory factory) => _factory = factory;

    private static string NewName() => $"Cat-{Guid.NewGuid():N}"[..20];

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<int> SeedCategoryAsync(string? name = null, bool active = true, int transactions = 0)
    {
        return await WithDbAsync(async db =>
        {
            var category = new TransactionCategory { Name = name ?? NewName(), Description = "seeded", IsActive = active };
            db.Categories.Add(category);
            await db.SaveChangesAsync();
            if (transactions > 0)
            {
                var userId = await db.Users.Select(u => u.Id).FirstAsync();
                for (var i = 0; i < transactions; i++)
                {
                    db.Transactions.Add(new Transaction
                    {
                        AccountId = "ACC-CATHTTP",
                        CategoryId = category.Id,
                        AmountMinor = 100,
                        Currency = "USD",
                        TransactionUtc = DateTime.UtcNow.AddDays(-1),
                        Location = "US",
                        Channel = "Online",
                        Source = TransactionSource.Manual,
                        CreatedByUserId = userId,
                        CreatedUtc = DateTime.UtcNow,
                    });
                }

                await db.SaveChangesAsync();
            }

            return category.Id;
        });
    }

    private Task<TransactionCategory?> FindAsync(int id) => WithDbAsync(db => db.Categories.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id));

    // ---- access (AC-A3) ----
    [Theory]
    [InlineData("/Admin/Categories")]
    [InlineData("/Admin/Categories/Create")]
    [InlineData("/Admin/Categories/1/Edit")]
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
    public async Task Get_NonAdmin_IsAccessDenied(string user)
    {
        var id = await SeedCategoryAsync();
        using var client = await _factory.SignedInAsync(user);

        foreach (var path in new[] { "/Admin/Categories", "/Admin/Categories/Create", $"/Admin/Categories/{id}/Edit" })
        {
            (await client.GetAsync(path)).IsAccessDenied().Should().BeTrue(path);
        }
    }

    [Theory]
    [InlineData("analyst")]
    [InlineData("auditor")]
    public async Task Post_NonAdmin_IsAccessDeniedAndChangesNothing(string user)
    {
        var id = await SeedCategoryAsync();
        var name = NewName();
        using var client = await _factory.SignedInAsync(user);

        var create = await client.PostFormAsync("/Admin/Categories/Create", new() { ["Name"] = name, ["IsActive"] = "true" });
        var edit = await client.PostFormAsync($"/Admin/Categories/{id}/Edit", new() { ["Name"] = "Hacked", ["IsActive"] = "false" });
        var delete = await client.PostFormAsync($"/Admin/Categories/{id}/Delete");

        create.IsAccessDenied().Should().BeTrue();
        edit.IsAccessDenied().Should().BeTrue();
        delete.IsAccessDenied().Should().BeTrue();
        (await WithDbAsync(db => db.Categories.CountAsync(c => c.Name == name))).Should().Be(0);
        (await FindAsync(id))!.Name.Should().NotBe("Hacked");
    }

    // ---- list ----
    [Fact]
    public async Task Get_List_ShowsCategoriesWithStatusUsageAndADeleteConfirmationTrigger()
    {
        var name = NewName();
        var id = await SeedCategoryAsync(name, active: false, transactions: 2);
        using var client = await _factory.SignedInAsync("admin");

        var html = await client.GetStringAsync("/Admin/Categories");

        html.Should().Contain(name).And.Contain("Inactive").And.Contain("Groceries");
        html.Should().Contain($"href=\"/Admin/Categories/{id}/Edit\"").And.Contain("href=\"/Admin/Categories/Create\"");
        html.Should().MatchRegex($"data-bs-toggle=\"modal\"[^>]*data-bs-target=\"#deleteConfirmModal\"[^>]*data-delete-url=\"/Admin/Categories/{id}/Delete\"[^>]*data-delete-name=\"{name}\"");
        html.Should().Contain("id=\"deleteConfirmModal\"");
    }

    // ---- create ----
    [Fact]
    public async Task Get_Create_ShowsTheForm()
    {
        using var client = await _factory.SignedInAsync("admin");

        var html = await client.GetStringAsync("/Admin/Categories/Create");

        html.Should().Contain("name=\"Name\"").And.Contain("name=\"Description\"").And.Contain("name=\"IsActive\"").And.Contain("__RequestVerificationToken");
    }

    [Fact]
    public async Task Post_Create_Valid_SavesAndShowsAMessageOnTheList()
    {
        var name = NewName();
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync("/Admin/Categories/Create", new() { ["Name"] = name, ["Description"] = "Notes", ["IsActive"] = "true" }, "/Admin/Categories/Create");
        var html = await client.GetStringAsync(response.PathOf());

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.PathOf().Should().Be("/Admin/Categories");
        html.Should().Contain($"Category &#x27;{name}&#x27; created.");
        var saved = await WithDbAsync(db => db.Categories.SingleAsync(c => c.Name == name));
        (saved.Description, saved.IsActive).Should().Be(("Notes", true));
    }

    [Fact]
    public async Task Post_Create_Empty_ShowsInlineErrorAndSavesNothing()
    {
        using var client = await _factory.SignedInAsync("admin");
        var before = await WithDbAsync(db => db.Categories.CountAsync());

        var response = await client.PostFormAsync("/Admin/Categories/Create", new() { ["Name"] = "  " }, "/Admin/Categories/Create");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Enter a name.");
        (await WithDbAsync(db => db.Categories.CountAsync())).Should().Be(before);
    }

    [Theory]
    [InlineData("Name", 101, "Name is too long (maximum 100 characters).")]
    [InlineData("Description", 501, "Description is too long (maximum 500 characters).")]
    public async Task Post_Create_TooLong_IsRejected(string field, int length, string message)
    {
        using var client = await _factory.SignedInAsync("admin");
        var form = new Dictionary<string, string> { ["Name"] = NewName(), [field] = new string('x', length) };

        var response = await client.PostFormAsync("/Admin/Categories/Create", form, "/Admin/Categories/Create");

        (await response.Content.ReadAsStringAsync()).Should().Contain(message);
        (await WithDbAsync(db => db.Categories.CountAsync(c => c.Name == form["Name"]))).Should().Be(0);
    }

    [Fact]
    public async Task Post_Create_DuplicateNameIgnoringCase_ShowsAnInlineError()
    {
        var name = NewName();
        await SeedCategoryAsync(name);
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync("/Admin/Categories/Create", new() { ["Name"] = name.ToUpperInvariant() }, "/Admin/Categories/Create");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("A category with this name already exists.");
        (await WithDbAsync(db => db.Categories.CountAsync(c => c.Name == name))).Should().Be(1);
    }

    [Fact]
    public async Task Post_Create_NameIsEncodedWhenShown()
    {
        using var client = await _factory.SignedInAsync("admin");
        var name = "<b>x</b>" + Guid.NewGuid().ToString("N")[..8];
        await client.PostFormAsync("/Admin/Categories/Create", new() { ["Name"] = name, ["IsActive"] = "true" }, "/Admin/Categories/Create");

        var html = await client.GetStringAsync("/Admin/Categories");

        html.Should().NotContain("<b>x</b>").And.Contain("&lt;b&gt;x&lt;/b&gt;");
    }

    [Fact]
    public async Task Post_Create_WithoutAntiforgeryToken_Returns400()
    {
        using var client = await _factory.SignedInAsync("admin");
        var name = NewName();

        var response = await client.PostAsync("/Admin/Categories/Create", new FormUrlEncodedContent(new Dictionary<string, string> { ["Name"] = name }));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await WithDbAsync(db => db.Categories.CountAsync(c => c.Name == name))).Should().Be(0);
    }

    // ---- edit ----
    [Fact]
    public async Task Get_Edit_ShowsTheCurrentValues_AndUnknownIs404()
    {
        var name = NewName();
        var id = await SeedCategoryAsync(name);
        using var client = await _factory.SignedInAsync("admin");

        var html = await client.GetStringAsync($"/Admin/Categories/{id}/Edit");

        html.Should().Contain($"value=\"{name}\"").And.Contain("seeded");
        (await client.GetAsync("/Admin/Categories/999999/Edit")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Post_Edit_Valid_SavesChanges()
    {
        var id = await SeedCategoryAsync();
        var newName = NewName();
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync($"/Admin/Categories/{id}/Edit", new() { ["Name"] = newName, ["Description"] = "changed", ["IsActive"] = "false" }, $"/Admin/Categories/{id}/Edit");
        var html = await client.GetStringAsync(response.PathOf());

        response.PathOf().Should().Be("/Admin/Categories");
        html.Should().Contain($"Category &#x27;{newName}&#x27; saved.");
        var saved = (await FindAsync(id))!;
        (saved.Name, saved.Description, saved.IsActive).Should().Be((newName, "changed", false)); // unchecked box posts the hidden "false"
    }

    [Fact]
    public async Task Post_Edit_DeactivateACategoryInUse_IsAllowed()
    {
        var id = await SeedCategoryAsync(transactions: 1);
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync($"/Admin/Categories/{id}/Edit", new() { ["Name"] = NewName(), ["IsActive"] = "false" }, $"/Admin/Categories/{id}/Edit");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await FindAsync(id))!.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Post_Edit_DuplicateName_ShowsAnInlineErrorAndKeepsTheOldName()
    {
        var other = NewName();
        await SeedCategoryAsync(other);
        var mine = NewName();
        var id = await SeedCategoryAsync(mine);
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync($"/Admin/Categories/{id}/Edit", new() { ["Name"] = other }, $"/Admin/Categories/{id}/Edit");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("A category with this name already exists.");
        (await FindAsync(id))!.Name.Should().Be(mine);
    }

    [Fact]
    public async Task Post_Edit_Unknown_Returns404()
    {
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync("/Admin/Categories/999999/Edit", new() { ["Name"] = "x" }, "/Admin/Categories");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---- AC-M3 and AC-M5: delete ----
    [Fact]
    public async Task Get_Delete_IsNotAllowed_SoNothingCanBeDeletedWithoutAPost()
    {
        var id = await SeedCategoryAsync();
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.GetAsync($"/Admin/Categories/{id}/Delete");

        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        (await FindAsync(id)).Should().NotBeNull();
    }

    [Fact]
    public async Task Post_Delete_UnusedCategory_IsRemovedWithAMessage()
    {
        var name = NewName();
        var id = await SeedCategoryAsync(name);
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync($"/Admin/Categories/{id}/Delete", tokenPage: "/Admin/Categories");
        var html = await client.GetStringAsync(response.PathOf());

        response.PathOf().Should().Be("/Admin/Categories");
        html.Should().Contain($"Category &#x27;{name}&#x27; deleted.");
        (await FindAsync(id)).Should().BeNull();
    }

    [Fact]
    public async Task Post_Delete_CategoryInUse_IsRefusedWithAnExplanationAndKept()
    {
        var name = NewName();
        var id = await SeedCategoryAsync(name, transactions: 3);
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync($"/Admin/Categories/{id}/Delete", tokenPage: "/Admin/Categories");
        var html = await client.GetStringAsync(response.PathOf());

        html.Should().Contain($"Category &#x27;{name}&#x27; is used by 3 transactions and cannot be deleted. Deactivate it instead.");
        (await FindAsync(id)).Should().NotBeNull();
    }

    [Fact]
    public async Task Post_Delete_Unknown_Returns404()
    {
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync("/Admin/Categories/999999/Delete", tokenPage: "/Admin/Categories");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Post_Delete_WithoutAntiforgeryToken_Returns400AndKeepsTheCategory()
    {
        var id = await SeedCategoryAsync();
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostAsync($"/Admin/Categories/{id}/Delete", new FormUrlEncodedContent(new Dictionary<string, string>()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await FindAsync(id)).Should().NotBeNull();
    }
}
