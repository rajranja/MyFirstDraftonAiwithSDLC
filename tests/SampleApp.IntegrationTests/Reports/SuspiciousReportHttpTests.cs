using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using SampleApp.Core.Domain;
using SampleApp.IntegrationTests.Admin;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Reports;

public sealed class SuspiciousReportHttpTests : IClassFixture<AuthAppFactory>
{
    private static int s_counter = 5000;

    private readonly AuthAppFactory _factory;
    private readonly ReportData _data;
    private readonly int _year = Interlocked.Increment(ref s_counter);

    public SuspiciousReportHttpTests(AuthAppFactory factory)
    {
        _factory = factory;
        _data = new ReportData(factory);
    }

    private static DateTime At(int year, int month, int day, int hour = 12) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    private static (RiskLevel, int, InvestigationStatus) Inv(RiskLevel level, int score, InvestigationStatus status) => (level, score, status);

    private string Range => $"from={_year}-03-01&to={_year}-03-31";

    private async Task SeedAsync()
    {
        await _data.AddAsync("ACC-HIGH", At(_year, 3, 1), ["LARGE_AMOUNT"], Inv(RiskLevel.High, 70, InvestigationStatus.New));
        await _data.AddAsync("ACC-MED1", At(_year, 3, 2), ["REPEATED_TXN"], Inv(RiskLevel.Medium, 40, InvestigationStatus.InReview));
        await _data.AddAsync("ACC-MED2", At(_year, 3, 3), ["REPEATED_TXN"], Inv(RiskLevel.Medium, 35, InvestigationStatus.Escalated));
        await _data.AddAsync("ACC-LOW", At(_year, 3, 4), ["UNUSUAL_LOCATION"], Inv(RiskLevel.Low, 20, InvestigationStatus.Closed));
        await _data.AddAsync("ACC-CLEAN", At(_year, 3, 5));
        await _data.AddAsync("ACC-APRIL", At(_year, 4, 1), ["LARGE_AMOUNT"], Inv(RiskLevel.High, 80, InvestigationStatus.New));
    }

    private async Task<string> GetAsync(string role, string path)
    {
        using var client = await _factory.SignedInAsync(role);
        return await client.GetStringAsync(path);
    }

    private async Task<HttpResponseMessage> ExportAsync(string role, string query)
    {
        using var client = await _factory.SignedInAsync(role);
        return await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, "/Reports/Suspicious/Export?" + query));
    }

    private static string[] Accounts(string html) =>
        Regex.Matches(html, "data-account=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToArray();

    private static string[] CsvLines(byte[] bytes) =>
        new UTF8Encoding(false).GetString(bytes).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    // ---- access ----
    [Theory]
    [InlineData("/Reports/Suspicious")]
    [InlineData("/Reports/Suspicious/Export")]
    public async Task Get_Anonymous_RedirectsToSignIn(string path)
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, path));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.PathOf().Should().Be("/Account/Login");
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("analyst")]
    [InlineData("auditor")]
    public async Task Get_EveryRole_CanViewAndExport(string role)
    {
        var page = await GetAsync(role, "/Reports/Suspicious");
        var export = await ExportAsync(role, Range);

        page.Should().Contain("Suspicious activity");
        export.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---- screen (AC-D3) ----
    [Fact]
    public async Task Get_DateFilter_ShowsOnlyFlaggedRowsInRange_HighestScoreFirst()
    {
        await SeedAsync();

        var html = await GetAsync("auditor", "/Reports/Suspicious?" + Range);

        Accounts(html).Should().Equal("ACC-HIGH", "ACC-MED1", "ACC-MED2", "ACC-LOW");
        html.Should().NotContain("ACC-CLEAN").And.NotContain("ACC-APRIL");
    }

    [Fact]
    public async Task Get_RiskAndStatusFilters_NarrowTheRows()
    {
        await SeedAsync();

        var risk = await GetAsync("admin", $"/Reports/Suspicious?{Range}&risk=Medium");
        var status = await GetAsync("admin", $"/Reports/Suspicious?{Range}&status=Escalated");
        var both = await GetAsync("admin", $"/Reports/Suspicious?{Range}&risk=Medium&status=InReview");
        var none = await GetAsync("admin", $"/Reports/Suspicious?{Range}&risk=High&status=Closed");

        Accounts(risk).Should().Equal("ACC-MED1", "ACC-MED2");
        Accounts(status).Should().Equal("ACC-MED2");
        Accounts(both).Should().Equal("ACC-MED1");
        Accounts(none).Should().BeEmpty();
        none.Should().Contain("No suspicious transactions match these filters.");
    }

    [Fact]
    public async Task Get_FilterFormKeepsTheChosenValues()
    {
        var html = await GetAsync("admin", $"/Reports/Suspicious?{Range}&risk=Medium&status=Escalated");

        html.Should().Contain($"value=\"{_year}-03-01\"").And.Contain($"value=\"{_year}-03-31\"");
        Regex.IsMatch(html, "<option value=\"Medium\" selected").Should().BeTrue();
        Regex.IsMatch(html, "<option value=\"Escalated\" selected").Should().BeTrue();
    }

    [Theory]
    [InlineData("risk=banana")]
    [InlineData("status=999")]
    [InlineData("from=abc&to=def")]
    [InlineData("page=-3")]
    [InlineData("page=abc")]
    [InlineData("risk=%3Cscript%3Ealert(1)%3C/script%3E")]
    public async Task Get_InvalidFilterValues_AreIgnored(string query)
    {
        var html = await GetAsync("admin", "/Reports/Suspicious?" + query);

        html.Should().Contain("Suspicious activity");
        html.Should().NotContain("<script>alert");
    }

    [Fact]
    public async Task Get_MoreThanOnePage_ShowsPaginationThatKeepsTheFilters()
    {
        for (var i = 1; i <= 25; i++)
        {
            await _data.AddAsync($"ACC-PG{i:D2}", At(_year, 6, 1).AddMinutes(i), ["LARGE_AMOUNT"], Inv(RiskLevel.Medium, 40, InvestigationStatus.New));
        }

        var query = $"from={_year}-06-01&to={_year}-06-30&risk=Medium";
        var page1 = await GetAsync("admin", "/Reports/Suspicious?" + query);
        var page2 = await GetAsync("admin", "/Reports/Suspicious?" + query + "&page=2");

        Accounts(page1).Should().HaveCount(20);
        Accounts(page2).Should().HaveCount(5);
        page1.Should().Contain("page=2").And.Contain("risk=Medium");
        page1.Should().Contain("25");
    }

    [Fact]
    public async Task Get_Rows_ShowDetailsEncodedAndRulesListed()
    {
        await _data.AddAsync("ACC-ENC", At(_year, 7, 1), ["LARGE_AMOUNT", "STRUCTURING"], Inv(RiskLevel.High, 70, InvestigationStatus.New), counterparty: "<b>Evil</b>");

        var html = await GetAsync("admin", $"/Reports/Suspicious?from={_year}-07-01&to={_year}-07-31");

        html.Should().Contain("&lt;b&gt;Evil&lt;/b&gt;").And.NotContain("<b>Evil</b>");
        html.Should().Contain("LARGE_AMOUNT, STRUCTURING").And.Contain("123.45");
    }

    [Fact]
    public async Task Get_ExportLink_CarriesTheCurrentFilters()
    {
        var html = await GetAsync("admin", $"/Reports/Suspicious?{Range}&risk=High&status=New");

        html.Should().Contain("id=\"export-csv\"");
        html.Should().Contain($"/Reports/Suspicious/Export?from={_year}-03-01&amp;to={_year}-03-31&amp;risk=High&amp;status=New");
    }

    // ---- export (AC-D3) ----
    [Fact]
    public async Task Export_ReturnsCsvDownloadWithSafeServerGeneratedName()
    {
        await SeedAsync();

        var response = await ExportAsync("auditor", Range);

        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        response.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        response.Content.Headers.ContentDisposition.FileName.Should().MatchRegex(@"^suspicious-activity-\d{8}-\d{6}\.csv$");
    }

    [Fact]
    public async Task Export_StartsWithUtf8BomAndHeaderRow()
    {
        var response = await ExportAsync("admin", Range);
        var bytes = await response.Content.ReadAsByteArrayAsync();

        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        CsvLines(bytes)[0].Should().Be("TransactionId,DateUtc,AccountId,Counterparty,Category,Amount,Currency,Location,Channel,RiskScore,RiskLevel,Status,Rules");
    }

    [Fact]
    public async Task Export_AppliesTheSameFiltersAsTheScreen()
    {
        await SeedAsync();
        const string query = "&risk=Medium";

        var screen = Accounts(await GetAsync("admin", "/Reports/Suspicious?" + Range + query));
        var response = await ExportAsync("admin", Range + query);
        var lines = CsvLines(await response.Content.ReadAsByteArrayAsync());

        lines.Skip(1).Select(l => l.Split(',')[2]).Should().Equal(screen).And.Equal("ACC-MED1", "ACC-MED2");
    }

    [Fact]
    public async Task Export_IncludesEveryMatchingRow_NotJustOnePage()
    {
        for (var i = 1; i <= 25; i++)
        {
            await _data.AddAsync($"ACC-EX{i:D2}", At(_year, 8, 1).AddMinutes(i), ["LARGE_AMOUNT"], Inv(RiskLevel.Low, 10, InvestigationStatus.New));
        }

        var response = await ExportAsync("admin", $"from={_year}-08-01&to={_year}-08-31");

        CsvLines(await response.Content.ReadAsByteArrayAsync()).Should().HaveCount(26);
    }

    [Fact]
    public async Task Export_NeutralisesFormulaLeadingCells()
    {
        await _data.AddAsync("=ACC", At(_year, 9, 1), ["LARGE_AMOUNT"], Inv(RiskLevel.High, 70, InvestigationStatus.New), counterparty: "@SUM(A1)", location: "+44");

        var response = await ExportAsync("admin", $"from={_year}-09-01&to={_year}-09-30");
        var row = CsvLines(await response.Content.ReadAsByteArrayAsync())[1].Split(',');

        row[2].Should().Be("'=ACC");
        row[3].Should().Be("'@SUM(A1)");
        row[7].Should().Be("'+44");
    }

    [Fact]
    public async Task Export_WithGarbageFilters_StillReturnsAFile()
    {
        var response = await ExportAsync("admin", "risk=banana&from=zzz&status=%00");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Export_KeepsTheMandatoryResponseHeaders()
    {
        var response = await ExportAsync("admin", Range);

        response.Headers.NonValidated["Cache-Control"].ToString().Should().Be("no-cache, must-revalidate");
        response.Headers.NonValidated["Pragma"].ToString().Should().Be("no-cache");
        response.Headers.NonValidated["X-Content-Type-Options"].ToString().Should().Be("nosniff");
    }
}
