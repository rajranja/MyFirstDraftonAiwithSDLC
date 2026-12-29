using System.Net;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Admin;

public sealed class AdminRulesHttpTests : IClassFixture<AuthAppFactory>
{
    private const string LargeJson = """{"thresholdMinor":500000}""";

    private readonly AuthAppFactory _factory;

    public AdminRulesHttpTests(AuthAppFactory factory) => _factory = factory;

    private static string NewCode() => $"H_{Guid.NewGuid():N}"[..14].ToUpperInvariant();

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<int> SeedRuleAsync(string? code = null, bool enabled = true, int flags = 0) =>
        WithDbAsync(async db =>
        {
            var rule = new FraudRule
            {
                Code = code ?? NewCode(),
                Name = "Seeded rule",
                Description = "seeded",
                Type = FraudRuleType.LargeAmount,
                ParametersJson = LargeJson,
                Weight = 10,
                IsEnabled = enabled,
            };
            db.FraudRules.Add(rule);
            await db.SaveChangesAsync();
            if (flags > 0)
            {
                var userId = await db.Users.Select(u => u.Id).FirstAsync();
                var categoryId = await db.Categories.Select(c => c.Id).FirstAsync();
                for (var i = 0; i < flags; i++)
                {
                    var transaction = new Transaction
                    {
                        AccountId = "ACC-RULEHTTP",
                        CategoryId = categoryId,
                        AmountMinor = 100,
                        Currency = "USD",
                        TransactionUtc = DateTime.UtcNow.AddDays(-1),
                        Location = "US",
                        Channel = "Online",
                        Source = TransactionSource.Manual,
                        CreatedByUserId = userId,
                        CreatedUtc = DateTime.UtcNow,
                    };
                    db.Transactions.Add(transaction);
                    db.Flags.Add(new TransactionFlag { Transaction = transaction, FraudRuleId = rule.Id, Reason = "x", Points = 1 });
                }

                await db.SaveChangesAsync();
            }

            return rule.Id;
        });

    private Task<FraudRule?> FindAsync(int id) => WithDbAsync(db => db.FraudRules.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id));

    private static Dictionary<string, string> CreateForm(string? code = null, string json = LargeJson) => new()
    {
        ["Code"] = code ?? NewCode(),
        ["Name"] = "Big payments",
        ["Description"] = "Flags big payments",
        ["Type"] = "LargeAmount",
        ["ParametersJson"] = json,
        ["Weight"] = "25",
        ["IsEnabled"] = "true",
    };

    // ---- access ----
    [Theory]
    [InlineData("/Admin/Rules")]
    [InlineData("/Admin/Rules/Create")]
    [InlineData("/Admin/Rules/1/Edit")]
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
        var id = await SeedRuleAsync();
        var code = NewCode();
        using var client = await _factory.SignedInAsync(user);

        foreach (var path in new[] { "/Admin/Rules", "/Admin/Rules/Create", $"/Admin/Rules/{id}/Edit" })
        {
            (await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, path))).IsAccessDenied().Should().BeTrue(path);
        }

        var create = await client.PostFormAsync("/Admin/Rules/Create", CreateForm(code));
        var edit = await client.PostFormAsync($"/Admin/Rules/{id}/Edit", new() { ["Name"] = "Hacked", ["Description"] = "x", ["ParametersJson"] = LargeJson, ["Weight"] = "5" });
        var disable = await client.PostFormAsync($"/Admin/Rules/{id}/Disable");
        var delete = await client.PostFormAsync($"/Admin/Rules/{id}/Delete");

        new[] { create, edit, disable, delete }.Should().OnlyContain(r => r.IsAccessDenied());
        (await WithDbAsync(db => db.FraudRules.AnyAsync(r => r.Code == code))).Should().BeFalse();
        var saved = (await FindAsync(id))!;
        (saved.Name, saved.IsEnabled).Should().Be(("Seeded rule", true));
    }

    // ---- list ----
    [Fact]
    public async Task Index_Admin_ListsRulesWithTypeWeightAndStatus()
    {
        var code = NewCode();
        await SeedRuleAsync(code, enabled: false);
        using var client = await _factory.SignedInAsync("admin");

        var html = await client.GetStringAsync("/Admin/Rules");

        html.Should().Contain(code).And.Contain("LARGE_AMOUNT").And.Contain("Large amount").And.Contain("Disabled").And.Contain("New rule");
    }

    [Fact]
    public async Task Index_DeleteButton_UsesTheSharedConfirmationModal()
    {
        var id = await SeedRuleAsync();
        using var client = await _factory.SignedInAsync("admin");

        var html = await client.GetStringAsync("/Admin/Rules");

        html.Should().Contain("data-bs-toggle=\"modal\"").And.Contain("data-bs-target=\"#deleteConfirmModal\"").And.Contain($"data-delete-url=\"/Admin/Rules/{id}/Delete\"");
    }

    // ---- create ----
    [Fact]
    public async Task Get_Create_ShowsFieldsAndParameterHelpForEveryType()
    {
        using var client = await _factory.SignedInAsync("admin");

        var html = await client.GetStringAsync("/Admin/Rules/Create");

        foreach (var field in new[] { "Code", "Name", "Description", "Type", "ParametersJson", "Weight", "IsEnabled", "__RequestVerificationToken" })
        {
            html.Should().Contain($"name=\"{field}\"");
        }

        html.Should().Contain("thresholdMinor").And.Contain("windowMinutes").And.Contain("lowerPercent").And.Contain("highRiskLocations");
    }

    [Fact]
    public async Task Post_Create_Valid_SavesRuleAndShowsMessage()
    {
        var code = NewCode();
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync("/Admin/Rules/Create", CreateForm(code), "/Admin/Rules/Create");
        var html = await client.GetStringAsync(response.PathOf());

        response.PathOf().Should().Be("/Admin/Rules");
        html.Should().Contain($"Rule &#x27;{code}&#x27; created.");
        var saved = await WithDbAsync(db => db.FraudRules.AsNoTracking().SingleAsync(r => r.Code == code));
        (saved.Type, saved.Weight, saved.IsEnabled, saved.ParametersJson).Should().Be((FraudRuleType.LargeAmount, 25, true, LargeJson));
    }

    [Fact]
    public async Task Post_Create_BlankFields_ShowsMessagesAndSavesNothing()
    {
        using var client = await _factory.SignedInAsync("admin");
        var form = new Dictionary<string, string> { ["Code"] = "", ["Name"] = "", ["Description"] = "", ["Type"] = "", ["ParametersJson"] = "", ["Weight"] = "" };

        var response = await client.PostFormAsync("/Admin/Rules/Create", form, "/Admin/Rules/Create");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Enter a code.").And.Contain("Enter a name.").And.Contain("Enter a description.")
            .And.Contain("Choose a rule type.").And.Contain("Enter the parameters as JSON.").And.Contain("Weight must be a whole number between 1 and 100.");
    }

    [Theory]
    [InlineData("lower_case")]
    [InlineData("HAS SPACE")]
    [InlineData("A")]
    public async Task Post_Create_InvalidCode_IsRejectedWithMessage(string code)
    {
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync("/Admin/Rules/Create", CreateForm(code), "/Admin/Rules/Create");
        var html = await response.Content.ReadAsStringAsync();

        html.Should().Contain("Code must be 2 to 50 characters: capital letters, digits and underscores only.");
        (await WithDbAsync(db => db.FraudRules.AnyAsync(r => r.Code == code))).Should().BeFalse();
    }

    [Fact]
    public async Task Post_Create_DuplicateCode_IsRejectedWithMessage()
    {
        var code = NewCode();
        await SeedRuleAsync(code);
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync("/Admin/Rules/Create", CreateForm(code), "/Admin/Rules/Create");
        var html = await response.Content.ReadAsStringAsync();

        html.Should().Contain("A rule with this code already exists.");
        (await WithDbAsync(db => db.FraudRules.CountAsync(r => r.Code == code))).Should().Be(1);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("101")]
    [InlineData("abc")]
    [InlineData("1.5")]
    public async Task Post_Create_BadWeight_IsRejectedWithMessage(string weight)
    {
        var form = CreateForm();
        form["Weight"] = weight;
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync("/Admin/Rules/Create", form, "/Admin/Rules/Create");
        var html = await response.Content.ReadAsStringAsync();

        html.Should().Contain("Weight must be a whole number between 1 and 100.");
        (await WithDbAsync(db => db.FraudRules.AnyAsync(r => r.Code == form["Code"]))).Should().BeFalse();
    }

    [Fact]
    public async Task Post_Create_BadParameters_ShowsEachProblemAndKeepsInput()
    {
        var form = CreateForm(json: """{"thresholdMinor":-5,"extra":1}""");
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync("/Admin/Rules/Create", form, "/Admin/Rules/Create");
        var html = await response.Content.ReadAsStringAsync();

        html.Should().Contain("Unknown parameter &#x27;extra&#x27;.").And.Contain("thresholdMinor must be a whole number between 1 and 9,000,000,000,000.");
        html.Should().Contain(form["Code"]);
        (await WithDbAsync(db => db.FraudRules.AnyAsync(r => r.Code == form["Code"]))).Should().BeFalse();
    }

    [Fact]
    public async Task Post_Create_ParametersForTheWrongType_AreRejected()
    {
        var form = CreateForm(json: """{"minCount":3,"windowMinutes":10}""");
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync("/Admin/Rules/Create", form, "/Admin/Rules/Create");
        var html = await response.Content.ReadAsStringAsync();

        html.Should().Contain("Missing parameter &#x27;thresholdMinor&#x27;.");
    }

    [Fact]
    public async Task Post_Create_WithoutAntiforgeryToken_IsRejected()
    {
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostAsync("/Admin/Rules/Create", new FormUrlEncodedContent(CreateForm()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- edit ----
    [Fact]
    public async Task Get_Edit_ShowsCodeAndTypeAsReadOnlyAndCurrentValues()
    {
        var code = NewCode();
        var id = await SeedRuleAsync(code);
        using var client = await _factory.SignedInAsync("admin");

        var html = await client.GetStringAsync($"/Admin/Rules/{id}/Edit");

        html.Should().Contain(code).And.Contain("Large amount").And.Contain("thresholdMinor").And.Contain("name=\"Weight\"");
        html.Should().NotContain("name=\"Code\"").And.NotContain("name=\"Type\"");
    }

    [Fact]
    public async Task Get_Edit_UnknownRule_Returns404()
    {
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, "/Admin/Rules/999999/Edit"));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Post_Edit_Valid_SavesChangesAndIgnoresPostedCodeAndType()
    {
        var code = NewCode();
        var id = await SeedRuleAsync(code);
        using var client = await _factory.SignedInAsync("admin");
        var form = new Dictionary<string, string>
        {
            ["Code"] = "HACKED_CODE",
            ["Type"] = "UnusualLocation",
            ["Name"] = "Renamed",
            ["Description"] = "Changed",
            ["ParametersJson"] = """{"thresholdMinor":900}""",
            ["Weight"] = "60",
            ["IsEnabled"] = "false",
        };

        var response = await client.PostFormAsync($"/Admin/Rules/{id}/Edit", form, $"/Admin/Rules/{id}/Edit");
        var html = await client.GetStringAsync(response.PathOf());

        response.PathOf().Should().Be("/Admin/Rules");
        html.Should().Contain($"Rule &#x27;{code}&#x27; saved.");
        var saved = (await FindAsync(id))!;
        (saved.Code, saved.Type, saved.Name, saved.Description, saved.ParametersJson, saved.Weight, saved.IsEnabled)
            .Should().Be((code, FraudRuleType.LargeAmount, "Renamed", "Changed", """{"thresholdMinor":900}""", 60, false));
    }

    [Fact]
    public async Task Post_Edit_BadParameters_ReShowsFormWithMessagesAndChangesNothing()
    {
        var id = await SeedRuleAsync();
        using var client = await _factory.SignedInAsync("admin");
        var form = new Dictionary<string, string> { ["Name"] = "Renamed", ["Description"] = "d", ["ParametersJson"] = """{"thresholdMinor":0}""", ["Weight"] = "10", ["IsEnabled"] = "true" };

        var response = await client.PostFormAsync($"/Admin/Rules/{id}/Edit", form, $"/Admin/Rules/{id}/Edit");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("thresholdMinor must be a whole number between 1 and 9,000,000,000,000.").And.Contain("Large amount");
        (await FindAsync(id))!.Name.Should().Be("Seeded rule");
    }

    [Fact]
    public async Task Post_Edit_UnknownRule_Returns404()
    {
        using var client = await _factory.SignedInAsync("admin");
        var form = new Dictionary<string, string> { ["Name"] = "n", ["Description"] = "d", ["ParametersJson"] = LargeJson, ["Weight"] = "10" };

        var response = await client.PostFormAsync("/Admin/Rules/999999/Edit", form);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---- enable / disable ----
    [Fact]
    public async Task Post_Disable_ThenEnable_TogglesAndShowsMessages()
    {
        var code = NewCode();
        var id = await SeedRuleAsync(code);
        using var client = await _factory.SignedInAsync("admin");

        var disable = await client.PostFormAsync($"/Admin/Rules/{id}/Disable", tokenPage: "/Admin/Rules");
        var disabledHtml = await client.GetStringAsync(disable.PathOf());
        (await FindAsync(id))!.IsEnabled.Should().BeFalse();
        disabledHtml.Should().Contain($"Rule &#x27;{code}&#x27; disabled.");

        var enable = await client.PostFormAsync($"/Admin/Rules/{id}/Enable", tokenPage: "/Admin/Rules");
        var enabledHtml = await client.GetStringAsync(enable.PathOf());
        (await FindAsync(id))!.IsEnabled.Should().BeTrue();
        enabledHtml.Should().Contain($"Rule &#x27;{code}&#x27; enabled.");
    }

    [Fact]
    public async Task Get_Disable_IsNotAllowed_AndUnknownRuleIs404()
    {
        var id = await SeedRuleAsync();
        using var client = await _factory.SignedInAsync("admin");

        var get = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, $"/Admin/Rules/{id}/Disable"));
        var unknown = await client.PostFormAsync("/Admin/Rules/999999/Disable", tokenPage: "/Admin/Rules");

        get.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await FindAsync(id))!.IsEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task Post_Disable_WithoutAntiforgeryToken_IsRejected()
    {
        var id = await SeedRuleAsync();
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostAsync($"/Admin/Rules/{id}/Disable", new FormUrlEncodedContent(new Dictionary<string, string>()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await FindAsync(id))!.IsEnabled.Should().BeTrue();
    }

    // ---- delete ----
    [Fact]
    public async Task Get_Delete_IsNotAllowed()
    {
        var id = await SeedRuleAsync();
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, $"/Admin/Rules/{id}/Delete"));

        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        (await FindAsync(id)).Should().NotBeNull();
    }

    [Fact]
    public async Task Post_Delete_UnusedRule_RemovesIt()
    {
        var code = NewCode();
        var id = await SeedRuleAsync(code);
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync($"/Admin/Rules/{id}/Delete", tokenPage: "/Admin/Rules");
        var html = await client.GetStringAsync(response.PathOf());

        html.Should().Contain($"Rule &#x27;{code}&#x27; deleted.");
        (await FindAsync(id)).Should().BeNull();
    }

    [Fact]
    public async Task Post_Delete_RuleWithFlags_IsRefusedWithAdvice()
    {
        var code = NewCode();
        var id = await SeedRuleAsync(code, flags: 2);
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync($"/Admin/Rules/{id}/Delete", tokenPage: "/Admin/Rules");
        var html = await client.GetStringAsync(response.PathOf());

        html.Should().Contain($"Rule &#x27;{code}&#x27; has 2 recorded flags and cannot be deleted. Disable it instead.");
        (await FindAsync(id)).Should().NotBeNull();
    }

    [Fact]
    public async Task Post_Delete_UnknownRule_Returns404()
    {
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostFormAsync("/Admin/Rules/999999/Delete", tokenPage: "/Admin/Rules");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Post_Delete_WithoutAntiforgeryToken_IsRejected()
    {
        var id = await SeedRuleAsync();
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostAsync($"/Admin/Rules/{id}/Delete", new FormUrlEncodedContent(new Dictionary<string, string>()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await FindAsync(id)).Should().NotBeNull();
    }

    // ---- effect on analysis ----
    [Fact]
    public async Task Post_Create_NormalisesParametersAndStoresWeightAndEnabledState()
    {
        using var client = await _factory.SignedInAsync("admin");
        var code = NewCode();
        var create = CreateForm(code, """{"thresholdMinor":1}""");
        create["Weight"] = "100";
        await client.PostFormAsync("/Admin/Rules/Create", create, "/Admin/Rules/Create");
        var id = await WithDbAsync(db => db.FraudRules.Where(r => r.Code == code).Select(r => r.Id).SingleAsync());

        var stored = (await FindAsync(id))!;

        stored.IsEnabled.Should().BeTrue();
        stored.Weight.Should().Be(100);
        stored.ParametersJson.Should().Be("""{"thresholdMinor":1}""");
    }
}
