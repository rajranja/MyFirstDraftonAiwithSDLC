using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace SampleApp.IntegrationTests.Ui;

public sealed class LayoutTests : IClassFixture<AppFactory>
{
    private readonly AppFactory _factory;

    public LayoutTests(AppFactory factory)
    {
        _factory = factory;
    }

    private async Task<string> GetHtmlAsync(string path)
    {
        using var client = _factory.CreateHttpsClient();
        var response = await client.GetAsync(path);
        return await response.Content.ReadAsStringAsync();
    }

    // ---- AC-X4 / design notes section 2: shared shell ----
    [Fact]
    public async Task Layout_RendersReferenceShell()
    {
        var html = await GetHtmlAsync("/");

        html.Should().Contain("data-theme=\"dark\"").And.Contain("data-bs-theme=\"dark\"");
        html.Should().Contain("<main id=\"wrapper\"");
        html.Should().Contain("class=\"landing-header\"");
        html.Should().Contain("class=\"logo-site\"");
        html.Should().Contain("landing-footer");
        html.Should().Contain("name=\"viewport\"").And.NotContain("maximum-scale");
    }

    [Fact]
    public async Task Layout_LoadsSelfHostedReferenceCssInOrder()
    {
        var html = await GetHtmlAsync("/");

        var links = Regex.Matches(html, "<link[^>]+rel=\"stylesheet\"[^>]*>").Select(m => m.Value).ToList();
        links.Should().HaveCount(3);
        links[0].Should().Contain("/css/reference-1.css");
        links[1].Should().Contain("/css/reference-2.css");
        links[2].Should().Contain("/css/site.css");
    }

    [Theory]
    [InlineData("/css/reference-1.css")]
    [InlineData("/css/reference-2.css")]
    [InlineData("/css/site.css")]
    [InlineData("/images/logo.svg")]
    [InlineData("/js/site.js")]
    [InlineData("/lib/bootstrap/dist/js/bootstrap.bundle.min.js")]
    public async Task StaticAssets_AreServedFromTheApp(string path)
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Layout_UsesNoExternalHostsNoVideoAndNoScaffoldBootstrapCss()
    {
        var html = await GetHtmlAsync("/");

        Regex.IsMatch(html, "(?:src|href)=\"https?://", RegexOptions.IgnoreCase).Should().BeFalse("all assets are self-hosted");
        html.Should().NotContain("<video");
        html.Should().NotContain("lib/bootstrap/dist/css");
        html.Should().NotContain("SampleApp.Web.styles.css");
    }

    [Fact]
    public async Task Layout_ScaffoldBootstrapCssIsGone()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.GetAsync("/lib/bootstrap/dist/css/bootstrap.min.css");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Layout_NavCollapsesOnSmallScreensWithAccessibleToggle()
    {
        var html = await GetHtmlAsync("/");

        html.Should().Contain("navbar-expand-lg");
        html.Should().MatchRegex("<button[^>]*navbar-toggler[^>]*aria-label=\"Toggle navigation\"");
        html.Should().Contain("id=\"mainNav\"");
    }

    [Fact]
    public async Task Layout_LoadsBootstrapJsAndSiteJsAfterContentEachWithNonce()
    {
        var html = await GetHtmlAsync("/");

        var scripts = Regex.Matches(html, "<script\\b[^>]*>").Select(m => m.Value).ToList();
        scripts.Should().Contain(s => s.Contains("bootstrap.bundle.min.js"));
        scripts.Should().Contain(s => s.Contains("/js/site.js"));
        scripts.Should().OnlyContain(s => s.Contains("nonce=\""));
    }

    [Fact]
    public async Task Layout_RendersDeleteConfirmationModalOnEveryPage()
    {
        var html = await GetHtmlAsync("/");

        html.Should().Contain("id=\"deleteConfirmModal\"");
    }

    // ---- AC-X3: friendly pages, no internals ----
    [Fact]
    public async Task UnknownUrl_Returns404WithFriendlyPageInTheShell()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.GetAsync("/this-does-not-exist");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        html.Should().Contain("<main id=\"wrapper\"").And.Contain("could not be found");
        html.Should().NotContainEquivalentOf("exception").And.NotContain("Development Mode");
    }

    [Fact]
    public async Task ErrorPage_ShowsGenericMessageWithoutDevelopmentGuidance()
    {
        var html = await GetHtmlAsync("/Home/Error");

        html.Should().Contain("Something went wrong");
        html.Should().NotContain("Development Mode").And.NotContain("ASPNETCORE_ENVIRONMENT");
    }
}
