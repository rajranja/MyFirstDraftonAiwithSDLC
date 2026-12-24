using System.Net;
using FluentAssertions;

namespace SampleApp.IntegrationTests.Auth;

/// <summary>AC-A3: the role rules are enforced on the server, not by hiding buttons.</summary>
public sealed class RoleEnforcementTests : IClassFixture<AuthAppFactory>
{
    private readonly AuthAppFactory _factory;

    public RoleEnforcementTests(AuthAppFactory factory)
    {
        _factory = factory;
    }

    // Written out independently of the Core matrix: (route, admin, analyst, auditor)
    public static TheoryData<string, string, bool> Cases()
    {
        var table = new (string Route, bool Admin, bool Analyst, bool Auditor)[]
        {
            ("viewdashboard", true, true, true),
            ("viewtransactions", true, true, true),
            ("addtransactions", true, true, false),
            ("viewinvestigations", true, true, true),
            ("investigate", false, true, false),
            ("managesystem", true, false, false),
            ("exportreports", true, true, true),
        };
        var data = new TheoryData<string, string, bool>();
        foreach (var row in table)
        {
            data.Add("admin", row.Route, row.Admin);
            data.Add("analyst", row.Route, row.Analyst);
            data.Add("auditor", row.Route, row.Auditor);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Get_PermissionProtectedEndpoint_AllowsOnlyTheRolesInTheSpec(string userName, string route, bool allowed)
    {
        using var client = _factory.CreateHttpsClient();
        await client.SignInAsync(userName);

        var response = await client.SendAsync(HttpAuthExtensions.Json(HttpMethod.Get, $"/_test/{route}"));

        response.StatusCode.Should().Be(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("addtransactions", "auditor")]
    [InlineData("investigate", "admin")]
    [InlineData("managesystem", "analyst")]
    public async Task Get_ForbiddenViewRequest_RedirectsToTheAccessDeniedPage(string route, string userName)
    {
        using var client = _factory.CreateHttpsClient();
        await client.SignInAsync(userName);

        var response = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, $"/_test/{route}"));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().Contain("/Account/AccessDenied");
    }

    [Theory]
    [InlineData("viewdashboard")]
    [InlineData("viewtransactions")]
    [InlineData("addtransactions")]
    [InlineData("viewinvestigations")]
    [InlineData("investigate")]
    [InlineData("managesystem")]
    [InlineData("exportreports")]
    public async Task Get_PermissionProtectedEndpoint_WithoutSignIn_NeverRunsTheAction(string route)
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.SendAsync(HttpAuthExtensions.Json(HttpMethod.Get, $"/_test/{route}"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_AccessDeniedPage_Returns403WithAFriendlyMessageInTheShell()
    {
        using var client = _factory.CreateHttpsClient();
        await client.SignInAsync("auditor");

        var response = await client.GetAsync("/Account/AccessDenied");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        html.Should().Contain("Access denied").And.Contain("You do not have permission").And.Contain("<main id=\"wrapper\"");
    }

    [Fact]
    public async Task Get_AccessDeniedPage_IsReachableWithoutSignIn()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.GetAsync("/Account/AccessDenied");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, "it shows the page, it does not redirect in a loop");
    }

    [Fact]
    public async Task Get_SignedInPage_RendersTheCollapsingNavWithAnAccessibleToggle()
    {
        using var client = _factory.CreateHttpsClient();
        await client.SignInAsync("admin");

        var html = await client.GetStringAsync("/");

        html.Should().Contain("navbar-expand-lg").And.Contain("id=\"mainNav\"");
        html.Should().MatchRegex("<button[^>]*navbar-toggler[^>]*aria-label=\"Toggle navigation\"");
    }

    [Fact]
    public async Task UnknownUrl_WhenSignedIn_Returns404WithFriendlyPageInTheShell()
    {
        using var client = _factory.CreateHttpsClient();
        await client.SignInAsync("admin");

        var response = await client.GetAsync("/this-does-not-exist");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        html.Should().Contain("<main id=\"wrapper\"").And.Contain("could not be found");
        html.Should().NotContainEquivalentOf("exception").And.NotContain("Development Mode");
    }

    [Fact]
    public async Task Get_SignInPage_HasNoNavigation()
    {
        using var client = _factory.CreateHttpsClient();

        var html = await client.GetStringAsync("/Account/Login");

        html.Should().NotContain("navbar-toggler").And.NotContain("mainNav");
    }

    [Fact]
    public async Task Get_Nav_OnlyShowsSignOutAndNameToSignedInUsers()
    {
        using var client = _factory.CreateHttpsClient();
        var anonymous = await client.GetStringAsync("/Account/Login");
        await client.SignInAsync("analyst");

        var signedIn = await client.GetStringAsync("/");

        anonymous.Should().NotContain("Sign out");
        signedIn.Should().Contain("Sign out").And.Contain("Fran Analyst");
    }
}
