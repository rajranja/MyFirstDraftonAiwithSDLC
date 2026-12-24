using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace SampleApp.IntegrationTests.Security;

public sealed class SecurityHeadersTests : IClassFixture<AppFactory>
{
    private readonly AppFactory _factory;

    public SecurityHeadersTests(AppFactory factory)
    {
        _factory = factory;
    }

    private static string? Raw(HttpResponseMessage response, string name) =>
        response.Headers.NonValidated.TryGetValues(name, out var values) ? values.ToString() : null;

    // ---- AC-X2: mandatory headers on a view, a static file and a 404, asserted from raw values ----
    [Theory]
    [InlineData("/")]
    [InlineData("/Account/Login")]
    [InlineData("/css/site.css")]
    [InlineData("/this-does-not-exist")]
    public async Task Get_AnyResponse_CarriesMandatorySecurityHeaders(string path)
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.GetAsync(path);

        Raw(response, "X-Content-Type-Options").Should().Be("nosniff");
        Raw(response, "X-XSS-Protection").Should().Be("0");
        Raw(response, "Cache-Control").Should().Be("no-cache, must-revalidate");
        Raw(response, "Pragma").Should().Be("no-cache");
        Raw(response, "Referrer-Policy").Should().Be("strict-origin-when-cross-origin");
        Raw(response, "Strict-Transport-Security").Should().Be("max-age=31536000; includeSubDomains; preload");
        Raw(response, "Content-Security-Policy").Should().Contain("script-src 'self' 'nonce-");
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/Account/Login")]
    [InlineData("/css/site.css")]
    [InlineData("/this-does-not-exist")]
    public async Task Get_AnyResponse_HidesServerAndPoweredByHeaders(string path)
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.GetAsync(path);

        (Raw(response, "Server") ?? string.Empty).Should().BeEmpty();
        (Raw(response, "X-Powered-By") ?? string.Empty).Should().BeEmpty();
    }

    // Regression: the in-memory test server has no Kestrel, so the header test above cannot see the Server header
    // Kestrel adds after middleware runs. Running the real app showed "Server: Kestrel".
    [Fact]
    public void Kestrel_IsConfiguredNotToAddServerHeader()
    {
        var options = _factory.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value;

        options.AddServerHeader.Should().BeFalse();
    }

    [Fact]
    public async Task Get_Csp_NeverAllowsUnsafeInlineOrEvalInScriptSrc()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.GetAsync("/");

        var csp = Raw(response, "Content-Security-Policy")!;
        var scriptSrc = csp.Split(';').Select(d => d.Trim()).First(d => d.StartsWith("script-src", StringComparison.Ordinal));
        scriptSrc.Should().NotContain("unsafe-inline").And.NotContain("unsafe-eval");
    }

    [Fact]
    public async Task Get_DevEnvironmentFlag_SkipsCspButKeepsOtherHeaders()
    {
        await using var dev = new DevAppFactory();
        using var client = dev.CreateHttpsClient();

        var response = await client.GetAsync("/");

        Raw(response, "Content-Security-Policy").Should().BeNull();
        Raw(response, "X-Content-Type-Options").Should().Be("nosniff");
    }

    // ---- AC-X1: every script tag carries the nonce announced in the CSP ----
    [Fact]
    public async Task Get_View_EveryScriptTagCarriesTheCspNonce()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.GetAsync("/Account/Login");
        var html = await response.Content.ReadAsStringAsync();

        var nonce = Regex.Match(Raw(response, "Content-Security-Policy")!, "'nonce-([^']+)'").Groups[1].Value;
        nonce.Length.Should().BeGreaterThanOrEqualTo(22); // 16 random bytes, Base64
        var scripts = Regex.Matches(html, "<script\\b[^>]*>", RegexOptions.IgnoreCase).Select(m => m.Value).ToList();
        scripts.Should().NotBeEmpty();
        scripts.Should().OnlyContain(s => s.Contains($"nonce=\"{nonce}\""));
        Regex.IsMatch(html, "\\son[a-z]+\\s*=", RegexOptions.IgnoreCase).Should().BeFalse("inline event handlers are forbidden");
    }

    [Fact]
    public async Task Get_SameSession_ReusesTheSameNonce()
    {
        using var client = _factory.CreateHttpsClient();

        var first = await client.GetAsync("/Account/Login");
        var second = await client.GetAsync("/Account/Login");

        Raw(second, "Content-Security-Policy").Should().Be(Raw(first, "Content-Security-Policy"));
    }

    [Fact]
    public async Task Get_DifferentSessions_UseDifferentNonces()
    {
        using var a = _factory.CreateHttpsClient();
        using var b = _factory.CreateHttpsClient();

        var ra = await a.GetAsync("/Account/Login");
        var rb = await b.GetAsync("/Account/Login");

        Raw(rb, "Content-Security-Policy").Should().NotBe(Raw(ra, "Content-Security-Policy"));
    }

    [Fact]
    public async Task Get_SessionCookie_IsSecureAndHttpOnly()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.GetAsync("/Account/Login");

        var cookie = response.Headers.GetValues("Set-Cookie").First(c => c.StartsWith(".SampleApp.Session", StringComparison.Ordinal));
        cookie.Should().ContainEquivalentOf("secure").And.ContainEquivalentOf("httponly");
    }

    // ---- Origin checks and CORS ----
    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("https://localhost.evil.example")]   // StartsWith-style bypass
    [InlineData("http://localhost")]                 // wrong scheme
    [InlineData("https://localhost:9999")]           // wrong port
    public async Task Post_DisallowedOrigin_Returns403(string origin)
    {
        using var client = _factory.CreateHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/anything");
        request.Headers.Add("Origin", origin);

        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Post_DisallowedReferer_Returns403()
    {
        using var client = _factory.CreateHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/anything");
        request.Headers.Add("Referer", "https://localhost.evil.example/page");

        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Post_MalformedReferer_Returns403WithoutThrowing()
    {
        using var client = _factory.CreateHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/anything");
        request.Headers.TryAddWithoutValidation("Referer", "not a uri at all");

        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Post_AllowedOrigin_IsNotRejectedByOriginCheck()
    {
        using var client = _factory.CreateHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/anything");
        request.Headers.Add("Origin", "https://localhost");

        var response = await client.SendAsync(request);

        response.StatusCode.Should().NotBe(System.Net.HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Options_AllowedOrigin_Returns204WithExactCorsHeaders()
    {
        using var client = _factory.CreateHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/anything");
        request.Headers.Add("Origin", "https://app.example.test:8443");

        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);
        Raw(response, "Access-Control-Allow-Origin").Should().Be("https://app.example.test:8443");
        Raw(response, "Access-Control-Allow-Headers").Should().Be("Token, Content-Type, Authorization, X-Requested-With");
        Raw(response, "Access-Control-Allow-Methods").Should().Be("GET, POST, PUT, DELETE");
        Raw(response, "Access-Control-Allow-Credentials").Should().Be("true");
        Raw(response, "Vary").Should().Contain("Origin");
    }

    [Fact]
    public async Task Options_DisallowedOrigin_Returns204WithoutCorsHeaders()
    {
        using var client = _factory.CreateHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/anything");
        request.Headers.Add("Origin", "https://evil.example");

        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);
        Raw(response, "Access-Control-Allow-Origin").Should().BeNull();
    }
}
