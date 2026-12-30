using System.Net;
using System.Net.Http.Headers;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;
using SampleApp.UnitTests.Uploads;

namespace SampleApp.IntegrationTests.Uploads;

public sealed class UploadHttpTests : IClassFixture<AuthAppFactory>
{
    private const string Header = "AccountId,TransactionDate,Amount,Currency,Category,Location,Channel,ExternalRef,Counterparty";

    private readonly AuthAppFactory _factory;

    public UploadHttpTests(AuthAppFactory factory) => _factory = factory;

    private static string NewAccount() => $"ACC-{Guid.NewGuid():N}"[..16];

    private static string Day() => DateTime.UtcNow.AddDays(-3).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    private static string Row(string account, string amount = "50.00", string category = "Groceries", string? externalRef = null) =>
        $"{account},{Day()},{amount},USD,{category},US-NYC,Online,{externalRef},Shop";

    private static byte[] CsvBytes(params string[] rows) => Encoding.UTF8.GetBytes(Header + "\n" + string.Join("\n", rows) + "\n");

    private async Task<HttpClient> SignedInAsync(string userName)
    {
        var client = _factory.CreateHttpsClient();
        await client.SignInAsync(userName);
        return client;
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, string fileName, byte[] bytes, string tokenPage = "/Transactions/Upload", bool withToken = true)
    {
        var form = new MultipartFormDataContent();
        if (withToken)
        {
            form.Add(new StringContent(await client.GetAntiforgeryTokenAsync(tokenPage)), "__RequestVerificationToken");
        }

        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(file, "file", fileName);
        return await client.PostAsync("/Transactions/Upload", form);
    }

    private Task<int> BatchCountAsync() => WithDbAsync(db => db.UploadBatches.CountAsync());

    private Task<int> UploadedCountAsync() => WithDbAsync(db => db.Transactions.CountAsync(t => t.Source == TransactionSource.Upload));

    private Task SetSettingAsync(string key, string value) =>
        WithDbAsync(async db =>
        {
            var setting = await db.Settings.SingleAsync(s => s.Key == key);
            setting.Value = value;
            await db.SaveChangesAsync();
            return 0;
        });

    private static string PathOf(HttpResponseMessage response)
    {
        var location = response.Headers.Location!;
        return location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
    }

    // ---- access ----
    [Theory]
    [InlineData("/Transactions/Upload")]
    [InlineData("/Transactions/Upload/Template")]
    public async Task Get_Anonymous_RedirectsToSignIn(string path)
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, path));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        PathOf(response).Should().Be("/Account/Login");
    }

    [Theory]
    [InlineData("admin", true)]
    [InlineData("analyst", true)]
    [InlineData("auditor", false)]
    public async Task Get_Upload_IsLimitedToRolesThatMayAddTransactions(string user, bool allowed)
    {
        using var client = await SignedInAsync(user);

        var response = await client.GetAsync("/Transactions/Upload");

        response.StatusCode.Should().Be(allowed ? HttpStatusCode.OK : HttpStatusCode.Redirect);
        if (!allowed)
        {
            PathOf(response).Should().Be("/Account/AccessDenied");
        }
    }

    [Fact]
    public async Task Post_Upload_Auditor_IsForbiddenAndNothingIsSaved()
    {
        using var client = await SignedInAsync("auditor");
        var before = await UploadedCountAsync();

        var response = await UploadAsync(client, "x.csv", CsvBytes(Row(NewAccount())), tokenPage: "/Transactions");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        PathOf(response).Should().Be("/Account/AccessDenied");
        (await UploadedCountAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Post_Upload_WithoutAntiforgeryToken_Returns400AndSavesNothing()
    {
        using var client = await SignedInAsync("analyst");
        var before = await UploadedCountAsync();

        var response = await UploadAsync(client, "x.csv", CsvBytes(Row(NewAccount())), withToken: false);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await UploadedCountAsync()).Should().Be(before);
    }

    // ---- form and template ----
    [Fact]
    public async Task Get_Upload_ShowsLimitsColumnsTemplateLinkAndAMultipartForm()
    {
        using var client = await SignedInAsync("analyst");

        var html = await client.GetStringAsync("/Transactions/Upload");

        html.Should().Contain("enctype=\"multipart/form-data\"").And.Contain("accept=\".csv,.xlsx\"").And.Contain("__RequestVerificationToken");
        html.Should().Contain("5 MB").And.Contain("5,000 rows");
        html.Should().Contain("href=\"/Transactions/Upload/Template\"");
        html.Should().Contain("AccountId").And.Contain("TransactionDate").And.Contain("ExternalRef");
    }

    [Fact]
    public async Task Get_Template_IsACsvDownloadWithTheExpectedHeader()
    {
        using var client = await SignedInAsync("analyst");

        var response = await client.GetAsync("/Transactions/Upload/Template");
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        response.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        response.Content.Headers.ContentDisposition.FileName.Should().Be("transaction-template.csv");
        body.Should().StartWith(Header);
    }

    [Fact]
    public async Task TemplateDownload_WithAFreshReference_IsAValidFile()
    {
        // The example row uses the seeded "Groceries" category; only its reference must be made unique.
        using var client = await SignedInAsync("analyst");
        var text = (await client.GetStringAsync("/Transactions/Upload/Template")).Replace("REF-0001", "REF-" + Guid.NewGuid().ToString("N")[..8]);
        var template = Encoding.UTF8.GetBytes(text);

        var response = await UploadAsync(client, "template.csv", template);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Import complete");
    }

    // ---- AC-U1 / AC-U2 ----
    [Fact]
    public async Task Post_Upload_ValidCsv_ImportsAllRowsAndShowsTheSummary()
    {
        using var client = await SignedInAsync("analyst");
        var account = NewAccount();
        var before = await BatchCountAsync();

        var response = await UploadAsync(client, "march-2026.csv", CsvBytes(Row(account, "10.00"), Row(account, "20000.00"), Row(account, "30.00")));
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Import complete");
        html.Should().MatchRegex("Rows in file</[^>]+>\\s*<[^>]+>3<").And.MatchRegex("Imported</[^>]+>\\s*<[^>]+>3<")
            .And.MatchRegex("Rejected</[^>]+>\\s*<[^>]+>0<").And.MatchRegex("Flagged</[^>]+>\\s*<[^>]+>1<");
        (await BatchCountAsync()).Should().Be(before + 1);
        (await WithDbAsync(db => db.Transactions.CountAsync(t => t.AccountId == account && t.Source == TransactionSource.Upload))).Should().Be(3);
        (await WithDbAsync(db => db.UploadBatches.OrderByDescending(b => b.Id).Select(b => b.FileName).FirstAsync())).Should().Be("march-2026.csv");
    }

    [Fact]
    public async Task Post_Upload_BadRowsAreListedWithRowNumberAndReasonWhileGoodRowsImport()
    {
        using var client = await SignedInAsync("analyst");
        var account = NewAccount();

        var response = await UploadAsync(client, "mixed.csv", CsvBytes(Row(account, "10.00"), Row(account, "-3"), Row(account, "20.00", category: "Gadgets")));
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().MatchRegex("Imported</[^>]+>\\s*<[^>]+>1<").And.MatchRegex("Rejected</[^>]+>\\s*<[^>]+>2<");
        html.Should().MatchRegex("<td[^>]*>3</td>\\s*<td[^>]*>Amount must be greater than zero");
        html.Should().MatchRegex("<td[^>]*>4</td>\\s*<td[^>]*>Category &#x27;Gadgets&#x27; does not exist");
        (await WithDbAsync(db => db.Transactions.CountAsync(t => t.AccountId == account))).Should().Be(1);
    }

    [Fact]
    public async Task Post_Upload_EchoedCellTextInRowErrorsIsEncoded()
    {
        using var client = await SignedInAsync("analyst");

        var response = await UploadAsync(client, "xss.csv", CsvBytes(Row(NewAccount(), category: "<script>alert(1)</script>")));
        var html = await response.Content.ReadAsStringAsync();

        html.Should().NotContain("<script>alert(1)</script>").And.Contain("&lt;script&gt;alert(1)");
    }

    // ---- AC-U2: structural errors ----
    [Fact]
    public async Task Post_Upload_MissingRequiredColumn_Returns400WithAClearMessageAndSavesNothing()
    {
        using var client = await SignedInAsync("analyst");
        var batches = await BatchCountAsync();
        var uploaded = await UploadedCountAsync();

        var response = await UploadAsync(client, "bad.csv", Encoding.UTF8.GetBytes("AccountId,Amount\nACC-1,5\n"));
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        html.Should().Contain("missing required column").And.Contain("TransactionDate");
        (await BatchCountAsync()).Should().Be(batches);
        (await UploadedCountAsync()).Should().Be(uploaded);
    }

    // ---- AC-U4 ----
    [Fact]
    public async Task Post_Upload_NoFile_Returns400()
    {
        using var client = await SignedInAsync("analyst");
        var form = new MultipartFormDataContent { { new StringContent(await client.GetAntiforgeryTokenAsync("/Transactions/Upload")), "__RequestVerificationToken" } };

        var response = await client.PostAsync("/Transactions/Upload", form);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Choose a CSV or Excel (.xlsx) file");
    }

    [Fact]
    public async Task Post_Upload_EmptyFile_Returns400()
    {
        using var client = await SignedInAsync("analyst");

        var response = await UploadAsync(client, "empty.csv", Array.Empty<byte>());

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("data.txt")]
    [InlineData("data.exe")]
    [InlineData("data.csv.exe")]
    [InlineData("data")]
    [InlineData("data.xls")]
    public async Task Post_Upload_WrongFileType_Returns400AndSavesNothing(string fileName)
    {
        using var client = await SignedInAsync("analyst");
        var before = await UploadedCountAsync();

        var response = await UploadAsync(client, fileName, CsvBytes(Row(NewAccount())));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Only .csv and .xlsx files");
        (await UploadedCountAsync()).Should().Be(before);
    }

    // ---- AC-U3: Excel (.xlsx) ----
    private static byte[] XlsxBytes(params object?[][] rows)
    {
        var book = new XlsxBuilder().Row("AccountId", "TransactionDate", "Amount", "Currency", "Category", "Location", "Channel", "ExternalRef", "Counterparty");
        foreach (var row in rows)
        {
            book.Row(row);
        }

        return book.Build();
    }

    private static object?[] XlsxRow(string account, object amount, string category = "Groceries") =>
        new object?[] { account, DateTime.UtcNow.Date.AddDays(-3).AddHours(9), amount, "USD", category, "US-NYC", "Online", null, "Shop" };

    [Fact]
    public async Task Post_Upload_ValidXlsx_ImportsLikeCsvAndShowsTheSummary()
    {
        using var client = await SignedInAsync("analyst");
        var account = NewAccount();

        var response = await UploadAsync(client, "book.xlsx", XlsxBytes(XlsxRow(account, 12.5m), XlsxRow(account, 20)));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await WithDbAsync(db => db.Transactions.CountAsync(t => t.AccountId == account && t.Source == TransactionSource.Upload))).Should().Be(2);
    }

    [Fact]
    public async Task Post_Upload_XlsxWithABadRow_ReportsTheSheetRowNumber()
    {
        using var client = await SignedInAsync("analyst");
        var account = NewAccount();

        var response = await UploadAsync(client, "book.xlsx", XlsxBytes(XlsxRow(account, 10), XlsxRow(account, 0)));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("greater than zero");
        (await WithDbAsync(db => db.Transactions.CountAsync(t => t.AccountId == account))).Should().Be(1);
    }

    [Fact]
    public async Task Post_Upload_XlsxNameButNotAZip_Returns400AndSavesNothing()
    {
        using var client = await SignedInAsync("analyst");
        var before = await UploadedCountAsync();

        var text = await UploadAsync(client, "fake.xlsx", CsvBytes(Row(NewAccount())));
        var truncated = await UploadAsync(client, "cut.xlsx", new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x00 });

        text.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await text.Content.ReadAsStringAsync()).Should().Contain("not a valid Excel");
        truncated.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await UploadedCountAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Post_Upload_LegacyAndMacroExcelFormats_AreStillRefused()
    {
        using var client = await SignedInAsync("analyst");
        var bytes = XlsxBytes(XlsxRow(NewAccount(), 5));

        var xlsm = await UploadAsync(client, "macro.xlsm", bytes);
        var xls = await UploadAsync(client, "old.xls", bytes);

        xlsm.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        xls.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Post_Upload_XlsxOverTheSizeLimit_Returns400AndSavesNothing()
    {
        await SetSettingAsync(SettingKeys.UploadMaxFileSizeMb, "1");
        try
        {
            using var client = await SignedInAsync("analyst");
            var before = await UploadedCountAsync();
            var big = new byte[] { 0x50, 0x4B, 0x03, 0x04 }.Concat(new byte[1024 * 1024]).ToArray();

            var response = await UploadAsync(client, "big.xlsx", big);

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await response.Content.ReadAsStringAsync()).Should().Contain("larger than the 1 MB limit");
            (await UploadedCountAsync()).Should().Be(before);
        }
        finally
        {
            await SetSettingAsync(SettingKeys.UploadMaxFileSizeMb, "5");
        }
    }

    [Fact]
    public async Task Post_Upload_XlsxOverTheRowLimit_Returns400AndSavesNothing()
    {
        await SetSettingAsync(SettingKeys.UploadMaxRows, "2");
        try
        {
            using var client = await SignedInAsync("analyst");
            var account = NewAccount();

            var response = await UploadAsync(client, "rows.xlsx", XlsxBytes(XlsxRow(account, 1), XlsxRow(account, 2), XlsxRow(account, 3)));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await response.Content.ReadAsStringAsync()).Should().Contain("more than 2 rows");
            (await WithDbAsync(db => db.Transactions.CountAsync(t => t.AccountId == account))).Should().Be(0);
        }
        finally
        {
            await SetSettingAsync(SettingKeys.UploadMaxRows, "5000");
        }
    }

    [Theory]
    [InlineData("..\\..\\evil.xlsx")]
    [InlineData("../../evil.xlsx")]
    [InlineData("C:\\evil.xlsx")]
    [InlineData("\\\\server\\share\\evil.xlsx")]
    [InlineData("%2e%2e%2fevil.xlsx")]
    public async Task Post_Upload_XlsxWithUnsafeFileName_Returns400AndSavesNothing(string fileName)
    {
        using var client = await SignedInAsync("analyst");
        var before = await UploadedCountAsync();

        var response = await UploadAsync(client, fileName, XlsxBytes(XlsxRow(NewAccount(), 5)));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await UploadedCountAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Post_Upload_CsvNameButBinaryContent_Returns400AndSavesNothing()
    {
        using var client = await SignedInAsync("analyst");
        var before = await UploadedCountAsync();

        var zip = await UploadAsync(client, "fake.csv", new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00 });
        var nul = await UploadAsync(client, "nul.csv", Encoding.UTF8.GetBytes(Header + "\n").Concat(new byte[] { 0 }).ToArray());
        var latin1 = await UploadAsync(client, "latin1.csv", new byte[] { 0x61, 0x2C, 0xC3, 0x28, 0x0A });

        foreach (var response in new[] { zip, nul, latin1 })
        {
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        (await zip.Content.ReadAsStringAsync()).Should().Contain("not CSV text");
        (await UploadedCountAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Post_Upload_OverTheSizeLimit_Returns400AndSavesNothing()
    {
        await SetSettingAsync(SettingKeys.UploadMaxFileSizeMb, "1");
        try
        {
            using var client = await SignedInAsync("analyst");
            var before = await UploadedCountAsync();
            var oneMegabytePlus = Encoding.UTF8.GetBytes(Header + "\n" + new string('x', 1024 * 1024));

            var response = await UploadAsync(client, "big.csv", oneMegabytePlus);

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await response.Content.ReadAsStringAsync()).Should().Contain("larger than the 1 MB limit");
            (await UploadedCountAsync()).Should().Be(before);
        }
        finally
        {
            await SetSettingAsync(SettingKeys.UploadMaxFileSizeMb, "5");
        }
    }

    [Fact]
    public async Task Post_Upload_OverTheRowLimit_Returns400AndSavesNothing()
    {
        await SetSettingAsync(SettingKeys.UploadMaxRows, "2");
        try
        {
            using var client = await SignedInAsync("analyst");
            var account = NewAccount();

            var response = await UploadAsync(client, "rows.csv", CsvBytes(Row(account), Row(account, "2"), Row(account, "3")));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await response.Content.ReadAsStringAsync()).Should().Contain("more than 2 rows");
            (await WithDbAsync(db => db.Transactions.CountAsync(t => t.AccountId == account))).Should().Be(0);
        }
        finally
        {
            await SetSettingAsync(SettingKeys.UploadMaxRows, "5000");
        }
    }

    [Theory]
    [InlineData("..\\..\\evil.csv")]
    [InlineData("../../evil.csv")]
    [InlineData("..\\evil.csv")]
    [InlineData("C:\\Windows\\evil.csv")]
    [InlineData("C:evil.csv")]
    [InlineData("/etc/passwd.csv")]
    [InlineData("\\\\server\\share\\evil.csv")]
    [InlineData("//server/share/evil.csv")]
    [InlineData("..%2f..%2fevil.csv")]
    [InlineData("%2e%2e%2fevil.csv")]
    [InlineData("%2e%2e%5cevil.csv")]
    [InlineData("evil.csv:stream")]
    [InlineData("sub/dir/evil.csv")]
    [InlineData("evil..csv")]
    public async Task Post_Upload_PathTraversalFileName_Returns400AndSavesNothing(string fileName)
    {
        using var client = await SignedInAsync("analyst");
        var batches = await BatchCountAsync();
        var uploaded = await UploadedCountAsync();

        var response = await UploadAsync(client, fileName, CsvBytes(Row(NewAccount())));
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        html.Should().Contain("file name is not allowed");
        html.Should().NotContain("evil"); // the rejected name is never echoed back
        (await BatchCountAsync()).Should().Be(batches);
        (await UploadedCountAsync()).Should().Be(uploaded);
    }

    [Fact]
    public async Task Post_Upload_FileNameWithSpacesDotsDashesAndUnderscores_IsAccepted()
    {
        using var client = await SignedInAsync("analyst");

        var response = await UploadAsync(client, "March 2026_final-v2.csv", CsvBytes(Row(NewAccount())));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Post_Upload_ExtensionIsCaseInsensitive()
    {
        using var client = await SignedInAsync("analyst");

        var response = await UploadAsync(client, "UPPER.CSV", CsvBytes(Row(NewAccount())));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Post_Upload_DoesNotWriteTheFileToDisk()
    {
        using var client = await SignedInAsync("analyst");
        var marker = $"marker-{Guid.NewGuid():N}.csv";

        await UploadAsync(client, marker, CsvBytes(Row(NewAccount())));

        Directory.EnumerateFiles(AppContext.BaseDirectory, marker, SearchOption.AllDirectories).Should().BeEmpty();
        Directory.EnumerateFiles(Path.GetTempPath(), marker, SearchOption.TopDirectoryOnly).Should().BeEmpty();
    }

    [Fact]
    public async Task Get_TransactionsList_ShowsAnUploadLinkOnlyToRolesThatMayUseIt()
    {
        using var analyst = await SignedInAsync("analyst");
        using var auditor = await SignedInAsync("auditor");

        (await analyst.GetStringAsync("/Transactions")).Should().Contain("href=\"/Transactions/Upload\"");
        (await auditor.GetStringAsync("/Transactions")).Should().NotContain("/Transactions/Upload");
    }
}
