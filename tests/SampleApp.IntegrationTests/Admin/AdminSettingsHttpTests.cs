using System.Net;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Admin;

public sealed class AdminSettingsHttpTests : IClassFixture<AuthAppFactory>
{
    private readonly AuthAppFactory _factory;

    public AdminSettingsHttpTests(AuthAppFactory factory) => _factory = factory;

    private async Task<Dictionary<string, string>> StoredAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Settings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value);
    }

    private static Dictionary<string, string> Defaults() => new()
    {
        [SettingKeys.RiskMediumThreshold] = "30",
        [SettingKeys.RiskHighThreshold] = "60",
        [SettingKeys.UploadMaxFileSizeMb] = "5",
        [SettingKeys.UploadMaxRows] = "5000",
        [SettingKeys.DashboardDefaultRangeDays] = "30",
    };

    private async Task RestoreAsync()
    {
        using var client = await _factory.SignedInAsync("admin");
        await client.PostFormAsync("/Admin/Settings", Defaults(), "/Admin/Settings");
    }

    [Fact]
    public async Task Get_Anonymous_RedirectsToSignIn()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, "/Admin/Settings"));

        response.PathOf().Should().Be("/Account/Login");
    }

    [Theory]
    [InlineData("analyst")]
    [InlineData("auditor")]
    public async Task GetAndPost_NonAdmin_AreAccessDeniedAndChangeNothing(string user)
    {
        var before = await StoredAsync();
        using var client = await _factory.SignedInAsync(user);

        var get = await client.GetAsync("/Admin/Settings");
        var post = await client.PostFormAsync("/Admin/Settings", new Dictionary<string, string>(Defaults()) { [SettingKeys.UploadMaxRows] = "10" });

        get.IsAccessDenied().Should().BeTrue();
        post.IsAccessDenied().Should().BeTrue();
        (await StoredAsync()).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Get_Admin_ShowsEverySettingWithItsCurrentValueAndDescription()
    {
        using var client = await _factory.SignedInAsync("admin");

        var html = await client.GetStringAsync("/Admin/Settings");

        foreach (var (key, value) in Defaults())
        {
            html.Should().MatchRegex($"name=\"{System.Text.RegularExpressions.Regex.Escape(key)}\"[^>]*value=\"{value}\"");
        }

        html.Should().Contain("Medium risk threshold").And.Contain("Maximum upload size (MB)").And.Contain("__RequestVerificationToken");
        html.Should().Contain("Risk score at or above which a transaction is Medium risk.");
    }

    [Fact]
    public async Task Post_Valid_SavesAndShowsAMessage()
    {
        using var client = await _factory.SignedInAsync("admin");
        try
        {
            var form = new Dictionary<string, string>(Defaults())
            {
                [SettingKeys.RiskMediumThreshold] = "20",
                [SettingKeys.RiskHighThreshold] = "50",
                [SettingKeys.DashboardDefaultRangeDays] = "7",
            };

            var response = await client.PostFormAsync("/Admin/Settings", form, "/Admin/Settings");
            var html = await client.GetStringAsync(response.PathOf());

            response.StatusCode.Should().Be(HttpStatusCode.Redirect);
            response.PathOf().Should().Be("/Admin/Settings");
            html.Should().Contain("Settings saved.");
            var stored = await StoredAsync();
            stored[SettingKeys.RiskMediumThreshold].Should().Be("20");
            stored[SettingKeys.RiskHighThreshold].Should().Be("50");
            stored[SettingKeys.DashboardDefaultRangeDays].Should().Be("7");
        }
        finally
        {
            await RestoreAsync();
        }
    }

    [Fact]
    public async Task Post_InvalidValues_ShowInlineErrorsKeepTheInputAndSaveNothing()
    {
        var before = await StoredAsync();
        using var client = await _factory.SignedInAsync("admin");
        var form = new Dictionary<string, string>(Defaults())
        {
            [SettingKeys.UploadMaxFileSizeMb] = "999",
            [SettingKeys.UploadMaxRows] = "abc",
            [SettingKeys.DashboardDefaultRangeDays] = "",
        };

        var response = await client.PostFormAsync("/Admin/Settings", form, "/Admin/Settings");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Maximum upload size (MB) must be a whole number between 1 and 50.");
        html.Should().Contain("Maximum rows per upload must be a whole number between 1 and 50,000.");
        html.Should().Contain("Default dashboard range (days) is required.");
        html.Should().MatchRegex("name=\"Upload.MaxRows\"[^>]*value=\"abc\"");
        (await StoredAsync()).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Post_MediumNotBelowHigh_ShowsTheErrorOnTheHighThreshold()
    {
        var before = await StoredAsync();
        using var client = await _factory.SignedInAsync("admin");
        var form = new Dictionary<string, string>(Defaults())
        {
            [SettingKeys.RiskMediumThreshold] = "60",
            [SettingKeys.RiskHighThreshold] = "60",
        };

        var response = await client.PostFormAsync("/Admin/Settings", form, "/Admin/Settings");

        (await response.Content.ReadAsStringAsync()).Should().Contain("The high risk threshold must be greater than the medium risk threshold.");
        (await StoredAsync()).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Post_UnknownField_IsIgnoredAndNeverStored()
    {
        var before = await StoredAsync();
        using var client = await _factory.SignedInAsync("admin");
        var form = new Dictionary<string, string>(Defaults()) { ["Evil.Key"] = "1" };

        await client.PostFormAsync("/Admin/Settings", form, "/Admin/Settings");

        (await StoredAsync()).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Post_WithoutAntiforgeryToken_Returns400()
    {
        using var client = await _factory.SignedInAsync("admin");

        var response = await client.PostAsync("/Admin/Settings", new FormUrlEncodedContent(Defaults()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
