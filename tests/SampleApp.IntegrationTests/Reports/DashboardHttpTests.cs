using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using SampleApp.Core.Domain;
using SampleApp.IntegrationTests.Admin;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Reports;

public sealed class DashboardHttpTests : IClassFixture<AuthAppFactory>
{
    private static int s_counter = 4000;

    private readonly AuthAppFactory _factory;
    private readonly ReportData _data;
    private readonly int _year = Interlocked.Increment(ref s_counter);

    public DashboardHttpTests(AuthAppFactory factory)
    {
        _factory = factory;
        _data = new ReportData(factory);
    }

    private static DateTime At(int year, int month, int day, int hour = 12) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    private static (RiskLevel, int, InvestigationStatus) Inv(RiskLevel level, int score, InvestigationStatus status) => (level, score, status);

    private string Range => $"from={_year}-03-01&to={_year}-03-10";

    private async Task SeedAsync()
    {
        await _data.AddAsync("ACC-A", At(_year, 3, 1), ["LARGE_AMOUNT", "STRUCTURING"], Inv(RiskLevel.High, 70, InvestigationStatus.New));
        await _data.AddAsync("ACC-A", At(_year, 3, 1, 15), ["LARGE_AMOUNT"], Inv(RiskLevel.Medium, 40, InvestigationStatus.InReview));
        await _data.AddAsync("ACC-B", At(_year, 3, 2), ["REPEATED_TXN"], Inv(RiskLevel.Medium, 35, InvestigationStatus.InReview));
        await _data.AddAsync("ACC-C", At(_year, 3, 5));
        await _data.AddAsync("ACC-C", At(_year, 3, 5, 18));
        await _data.AddAsync("ACC-A", At(_year, 3, 10, 23), ["UNUSUAL_LOCATION"], Inv(RiskLevel.Low, 20, InvestigationStatus.Escalated));
        await _data.AddAsync("ACC-D", At(_year, 3, 3), null, Inv(RiskLevel.Low, 0, InvestigationStatus.New));
        await _data.AddAsync("ACC-OUT", At(_year, 3, 11, 0), ["LARGE_AMOUNT"], Inv(RiskLevel.High, 90, InvestigationStatus.New));
    }

    private async Task<string> GetAsync(string role, string path)
    {
        using var client = await _factory.SignedInAsync(role);
        return await client.GetStringAsync(path);
    }

    private static string Kpi(string html, string name) =>
        Regex.Match(html, $"data-kpi=\"{name}\"[^>]*>\\s*([^<]+?)\\s*<").Groups[1].Value;

    private static int Row(string html, string chart, string key) =>
        int.Parse(Regex.Match(html, $"data-chart=\"{chart}\"[^>]*data-key=\"{key}\"[^>]*data-value=\"(\\d+)\"").Groups[1].Value, CultureInfo.InvariantCulture);

    // ---- access ----
    [Fact]
    public async Task Get_Anonymous_RedirectsToSignIn()
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, "/"));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.PathOf().Should().Be("/Account/Login");
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("analyst")]
    [InlineData("auditor")]
    public async Task Get_EveryRole_CanViewTheDashboard(string role)
    {
        var html = await GetAsync(role, "/");

        html.Should().Contain("Dashboard").And.Contain("data-kpi=\"total\"");
    }

    // ---- figures (AC-D1, AC-D2) ----
    [Fact]
    public async Task Get_KnownDataSet_ShowsTheExpectedFigures()
    {
        await SeedAsync();

        var html = await GetAsync("auditor", "/?" + Range);

        Kpi(html, "total").Should().Be("7");
        Kpi(html, "flagged").Should().Be("4");
        Kpi(html, "percent").Should().Be("57.1%");
        (Row(html, "risk", "Low"), Row(html, "risk", "Medium"), Row(html, "risk", "High")).Should().Be((1, 2, 1));
        (Row(html, "status", "New"), Row(html, "status", "InReview"), Row(html, "status", "Escalated"), Row(html, "status", "Closed")).Should().Be((1, 2, 1, 0));
    }

    [Fact]
    public async Task Get_KnownDataSet_ShowsTrendBucketsAndTopLists()
    {
        await SeedAsync();

        var html = await GetAsync("analyst", "/?" + Range);

        html.Should().Contain("data-chart=\"trend\"").And.Contain("data-granularity=\"Day\"");
        html.Should().Contain($"data-start=\"{_year}-03-01\" data-total=\"2\" data-flagged=\"2\"");
        html.Should().Contain($"data-start=\"{_year}-03-10\" data-total=\"1\" data-flagged=\"1\"");
        html.Should().Contain("data-rule=\"LARGE_AMOUNT\"").And.Contain("data-account=\"ACC-A\"");
        Regex.Match(html, "data-rule=\"LARGE_AMOUNT\"[^>]*data-count=\"(\\d+)\"").Groups[1].Value.Should().Be("2");
        Regex.Match(html, "data-account=\"ACC-A\"[^>]*data-count=\"(\\d+)\"").Groups[1].Value.Should().Be("3");
        html.Should().NotContain("ACC-OUT");
    }

    [Fact]
    public async Task Get_FiltersKeepTheChosenDatesInTheForm()
    {
        var html = await GetAsync("admin", "/?" + Range);

        html.Should().Contain($"value=\"{_year}-03-01\"").And.Contain($"value=\"{_year}-03-10\"");
    }

    [Fact]
    public async Task Get_NoDates_UsesTheDefaultRangeEndingToday()
    {
        var html = await GetAsync("admin", "/");

        var today = DateTime.UtcNow.Date;
        var expected = new[] { today, today.AddDays(-1) }.Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var toValue = Regex.Match(html, "id=\"to\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var fromValue = Regex.Match(html, "id=\"from\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        expected.Should().Contain(toValue);
        (DateTime.ParseExact(toValue, "yyyy-MM-dd", CultureInfo.InvariantCulture) - DateTime.ParseExact(fromValue, "yyyy-MM-dd", CultureInfo.InvariantCulture)).Days.Should().Be(29);
    }

    [Fact]
    public async Task Get_FromAfterTo_ShowsNoticeAndUsesDefaultRange()
    {
        var html = await GetAsync("admin", $"/?from={_year}-03-20&to={_year}-03-01");

        html.Should().Contain("The From date is after the To date, so the default range is shown.");
        html.Should().NotContain($"value=\"{_year}-03-20\"");
    }

    [Fact]
    public async Task Get_RangeOverAYear_ShowsShortenedNotice()
    {
        var html = await GetAsync("admin", "/?from=2000-01-01&to=2001-12-31");

        html.Should().Contain("The range is limited to 366 days, so the start date was moved forward.");
    }

    [Theory]
    [InlineData("/?from=abc&to=def")]
    [InlineData("/?from=2026-13-45")]
    [InlineData("/?from=%3Cscript%3E&to=--")]
    [InlineData("/?from=&to=")]
    public async Task Get_GarbageDates_AreIgnoredAndPageStillRenders(string path)
    {
        var html = await GetAsync("admin", path);

        html.Should().Contain("data-kpi=\"total\"");
        html.Should().NotContain("<script>alert");
    }

    [Fact]
    public async Task Get_EmptyRange_ShowsEmptyMessageAndZeros()
    {
        var html = await GetAsync("admin", "/?from=2020-01-01&to=2020-01-05");

        html.Should().Contain("No transactions in this date range.");
        Kpi(html, "total").Should().Be("0");
        Kpi(html, "percent").Should().Be("0.0%");
    }

    [Fact]
    public async Task Get_AccountIdsAreHtmlEncoded()
    {
        await _data.AddAsync("<i>X</i>", At(_year, 5, 1), ["LARGE_AMOUNT"], Inv(RiskLevel.Medium, 40, InvestigationStatus.New));

        var html = await GetAsync("admin", $"/?from={_year}-05-01&to={_year}-05-31");

        html.Should().Contain("&lt;i&gt;X&lt;/i&gt;").And.NotContain("<i>X</i>");
    }

    [Fact]
    public async Task Get_Dashboard_HasChartsWithoutInlineStylesOrScriptsOfItsOwn()
    {
        await SeedAsync();

        var html = await GetAsync("admin", "/?" + Range);

        html.Should().Contain("<svg").And.Contain("role=\"img\"");
        html.Should().NotContain("style=\"");
        Regex.Matches(html, "<script(?![^>]*nonce=)").Should().BeEmpty();
    }

    [Fact]
    public async Task Get_Dashboard_LinksToTheReportForTheSameDates()
    {
        var html = await GetAsync("admin", "/?" + Range);

        html.Should().Contain($"/Reports/Suspicious?from={_year}-03-01&amp;to={_year}-03-10");
    }
}
