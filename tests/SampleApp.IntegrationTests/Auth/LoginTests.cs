using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;

namespace SampleApp.IntegrationTests.Auth;

public sealed class LoginTests : IClassFixture<AuthAppFactory>
{
    private const string GenericError = "Invalid user name or password.";
    private readonly AuthAppFactory _factory;

    public LoginTests(AuthAppFactory factory)
    {
        _factory = factory;
    }

    // ---- AC-A1: unauthenticated requests ----
    [Fact]
    public async Task Get_RootWithoutSignIn_RedirectsToLoginKeepingTheReturnUrl()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.GetAsync("/");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().Contain("/Account/Login?ReturnUrl=%2F");
    }

    [Fact]
    public async Task Get_ProtectedViewWithoutSignIn_RedirectsToLogin()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, "/_test/anyone"));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().Contain("/Account/Login");
    }

    [Fact]
    public async Task Get_ProtectedEndpointWithJsonAcceptHeaderAndNoSignIn_Returns401InsteadOfRedirecting()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.SendAsync(HttpAuthExtensions.Json(HttpMethod.Get, "/_test/anyone"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.Location.Should().BeNull();
    }

    [Fact]
    public async Task Get_ProtectedEndpointFromAjaxWithoutSignIn_Returns401()
    {
        using var client = _factory.CreateHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/_test/anyone");
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");

        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_LoginPage_IsAvailableWithoutSignIn()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.GetAsync("/Account/Login");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---- AC-A2: the login form ----
    [Fact]
    public async Task Get_LoginPage_RendersAPostFormWithAntiforgeryAndAMaskedPasswordField()
    {
        using var client = _factory.CreateHttpsClient();

        var html = await client.GetStringAsync("/Account/Login");

        html.Should().MatchRegex("<form[^>]*method=\"post\"");
        html.Should().Contain("name=\"__RequestVerificationToken\"");
        html.Should().MatchRegex("<input[^>]*name=\"UserName\"[^>]*autocomplete=\"username\"|<input[^>]*autocomplete=\"username\"[^>]*name=\"UserName\"");
        html.Should().MatchRegex("<input[^>]*type=\"password\"[^>]*name=\"Password\"|<input[^>]*name=\"Password\"[^>]*type=\"password\"");
        html.Should().NotMatchRegex("<input[^>]*type=\"password\"[^>]*value=\"[^\"]+\"");
        html.Should().Contain("<main id=\"wrapper\"", "the login page uses the shared layout");
        html.Should().NotContain("Sign out");
    }

    [Theory]
    [InlineData("admin", "Alex Admin")]
    [InlineData("analyst", "Fran Analyst")]
    [InlineData("auditor", "Avery Auditor")]
    public async Task Post_Login_SeededUserSignsInAndSeesTheirNameAndSignOut(string userName, string displayName)
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.PostLoginAsync(userName, AuthAppFactory.Password);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().EndWith("/");
        var home = await client.GetAsync("/");
        home.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await home.Content.ReadAsStringAsync();
        html.Should().Contain(displayName).And.Contain("Sign out");
        html.Should().MatchRegex("<form[^>]*method=\"post\"[^>]*action=\"/Account/Logout\"");
    }

    [Fact]
    public async Task Post_Login_UserNameIsCaseInsensitive()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.PostLoginAsync("ADMIN", AuthAppFactory.Password);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task Post_Login_WithLocalReturnUrl_RedirectsThere()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.PostLoginAsync("admin", AuthAppFactory.Password, "/_test/anyone");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().EndWith("/_test/anyone");
    }

    [Theory]
    [InlineData("https://evil.example/phish")]
    [InlineData("//evil.example/phish")]
    [InlineData("/\\evil.example")]
    [InlineData("javascript:alert(1)")]
    public async Task Post_Login_WithNonLocalReturnUrl_IgnoresItAndGoesHome(string returnUrl)
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.PostLoginAsync("admin", AuthAppFactory.Password, returnUrl);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().NotContain("evil").And.NotContain("javascript");
        response.Headers.Location.ToString().Should().EndWith("/");
    }

    // ---- AC-A2: no user enumeration ----
    [Fact]
    public async Task Post_Login_EveryFailureMode_ShowsTheSameGenericMessageAndStatus()
    {
        using var client = _factory.CreateHttpsClient();
        var activeUser = await _factory.CreateUserAsync();
        var inactiveUser = await _factory.CreateUserAsync(active: false);
        var lockedUser = await _factory.CreateUserAsync();
        for (var i = 0; i < 5; i++)
        {
            await client.PostLoginAsync(lockedUser, "wrong-password");
        }

        var attempts = new (string Label, string User, string Pass)[]
        {
            ("wrong password", activeUser, "wrong-password"),
            ("unknown user", "no-such-user", AuthAppFactory.Password),
            ("inactive user, right password", inactiveUser, AuthAppFactory.Password),
            ("locked user, right password", lockedUser, AuthAppFactory.Password),
        };

        foreach (var (label, user, pass) in attempts)
        {
            var response = await client.PostLoginAsync(user, pass);
            response.StatusCode.Should().Be(HttpStatusCode.OK, label);
            (await response.LoginErrorAsync()).Should().Be(GenericError, label);
            var html = await response.Content.ReadAsStringAsync();
            html.Should().NotContainEquivalentOf("locked", label).And.NotContainEquivalentOf("inactive", label)
                .And.NotContainEquivalentOf("not found", label)
                .And.NotContainEquivalentOf("does not exist", label);
        }
    }

    [Fact]
    public async Task Post_Login_Failure_DoesNotEchoThePasswordBack()
    {
        using var client = _factory.CreateHttpsClient();
        const string typed = "Secret-Value-123!";

        var response = await client.PostLoginAsync("admin-not-really", typed);

        (await response.Content.ReadAsStringAsync()).Should().NotContain(typed);
    }

    [Fact]
    public async Task Post_Login_Failure_DoesNotSignTheUserIn()
    {
        using var client = _factory.CreateHttpsClient();
        var user = await _factory.CreateUserAsync();

        await client.PostLoginAsync(user, "wrong-password");

        (await client.GetAsync("/")).StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task Post_Login_BlankFields_ShowFriendlyRequiredMessagesInsteadOfTheGenericFailure()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.PostLoginAsync(string.Empty, string.Empty);
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Enter your user name.").And.Contain("Enter your password.");
        html.Should().NotContain(GenericError);
    }

    // ---- AC-A2: inactive or changed accounts lose access without waiting for the cookie to expire ----
    [Fact]
    public async Task Get_Protected_AfterTheUserIsDeactivated_RedirectsToLogin()
    {
        using var client = _factory.CreateHttpsClient();
        var user = await _factory.CreateUserAsync();
        await client.SignInAsync(user);
        (await client.GetAsync("/_test/anyone")).StatusCode.Should().Be(HttpStatusCode.OK);

        await _factory.UpdateUserAsync(user, u => u.IsActive = false);

        (await client.GetAsync("/_test/anyone")).StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task Get_Protected_AfterTheUserRoleChanges_TheNewRoleAppliesImmediately()
    {
        using var client = _factory.CreateHttpsClient();
        var user = await _factory.CreateUserAsync(UserRole.Admin);
        await client.SignInAsync(user);
        (await client.GetAsync("/_test/managesystem")).StatusCode.Should().Be(HttpStatusCode.OK);

        await _factory.UpdateUserAsync(user, u => u.Role = UserRole.Auditor);

        var response = await client.SendAsync(HttpAuthExtensions.Json(HttpMethod.Get, "/_test/managesystem"));
        response.StatusCode.Should().NotBe(HttpStatusCode.OK, "an Auditor must not keep Admin access");
    }

    [Fact]
    public async Task Get_Protected_AfterTheUserIsDeleted_RedirectsToLogin()
    {
        using var client = _factory.CreateHttpsClient();
        var user = await _factory.CreateUserAsync();
        await client.SignInAsync(user);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SampleApp.Infrastructure.Data.AppDbContext>();
            db.Users.Remove(await db.Users.SingleAsync(u => u.UserName == user));
            await db.SaveChangesAsync();
        }

        (await client.GetAsync("/_test/anyone")).StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    // ---- sign out ----
    [Fact]
    public async Task Post_Logout_SignsOutAndProtectedPagesRedirectAgain()
    {
        using var client = _factory.CreateHttpsClient();
        await client.SignInAsync("admin");
        var token = await client.GetAntiforgeryTokenAsync("/");

        var response = await client.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().Contain("/Account/Login");
        (await client.GetAsync("/")).StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task Get_Logout_IsNotAllowed()
    {
        using var client = _factory.CreateHttpsClient();
        await client.SignInAsync("admin");

        var response = await client.GetAsync("/Account/Logout");

        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task Post_Login_RotatesTheScriptNonceSoNothingIsCarriedAcrossTheSignIn()
    {
        using var client = _factory.CreateHttpsClient();
        var before = await client.GetAsync("/Account/Login");
        var nonceBefore = Regex.Match(before.Headers.GetValues("Content-Security-Policy").Single(), "'nonce-([^']+)'").Groups[1].Value;
        await client.SignInAsync("admin");

        var after = await client.GetAsync("/");
        var nonceAfter = Regex.Match(after.Headers.GetValues("Content-Security-Policy").Single(), "'nonce-([^']+)'").Groups[1].Value;

        nonceBefore.Should().NotBeNullOrEmpty();
        nonceAfter.Should().NotBeNullOrEmpty().And.NotBe(nonceBefore);
    }

    // ---- AC-A4: cookies and antiforgery ----
    [Fact]
    public async Task Post_Login_AuthCookieIsSecureHttpOnlyAndSameSite()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.PostLoginAsync("admin", AuthAppFactory.Password);

        var cookie = response.SetCookies().Single(c => c.StartsWith(".SampleApp.Auth=", StringComparison.Ordinal));
        cookie.Should().ContainEquivalentOf("secure").And.ContainEquivalentOf("httponly").And.ContainEquivalentOf("samesite=lax");
        cookie.Should().NotContainEquivalentOf("expires=", "the auth cookie is a session cookie, not a persistent one");
    }

    [Fact]
    public async Task Get_LoginPage_SessionAndAntiforgeryCookiesAreSecureAndHttpOnly()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.GetAsync("/Account/Login");

        var cookies = response.SetCookies();
        foreach (var name in new[] { ".SampleApp.Session=", ".SampleApp.Antiforgery=" })
        {
            cookies.Single(c => c.StartsWith(name, StringComparison.Ordinal))
                .Should().ContainEquivalentOf("secure").And.ContainEquivalentOf("httponly");
        }
    }

    [Fact]
    public async Task Post_Login_WithoutAntiforgeryToken_Returns400()
    {
        using var client = _factory.CreateHttpsClient();
        await client.GetAsync("/Account/Login");

        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserName"] = "admin",
            ["Password"] = AuthAppFactory.Password,
        }));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/")).StatusCode.Should().Be(HttpStatusCode.Redirect, "no sign-in happened");
    }

    [Fact]
    public async Task Post_Logout_WithoutAntiforgeryToken_Returns400()
    {
        using var client = _factory.CreateHttpsClient();
        await client.SignInAsync("admin");

        var response = await client.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string, string>()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/")).StatusCode.Should().Be(HttpStatusCode.OK, "still signed in");
    }

    [Fact]
    public async Task Post_AnyStateChangingEndpoint_IsProtectedByTheGlobalAntiforgeryFilter()
    {
        using var client = _factory.CreateHttpsClient();
        await client.SignInAsync("admin");

        var without = await client.PostAsync("/_test/post", new FormUrlEncodedContent(new Dictionary<string, string>()));
        var token = await client.GetAntiforgeryTokenAsync("/");
        var with = await client.PostAsync("/_test/post", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));

        without.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        with.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Post_Login_FromAnOriginThatIsNotAllowed_Returns403()
    {
        using var client = _factory.CreateHttpsClient();
        var token = await client.GetAntiforgeryTokenAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/Account/Login")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["UserName"] = "admin",
                ["Password"] = AuthAppFactory.Password,
                ["__RequestVerificationToken"] = token,
            }),
        };
        request.Headers.Add("Origin", "https://evil.example");

        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
