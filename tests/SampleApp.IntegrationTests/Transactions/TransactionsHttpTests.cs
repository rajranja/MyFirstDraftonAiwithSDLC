using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Transactions;

public sealed class TransactionsHttpTests : IClassFixture<AuthAppFactory>, IAsyncLifetime
{
    private readonly AuthAppFactory _factory;
    private int _groceries;

    public TransactionsHttpTests(AuthAppFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        _groceries = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Categories.Where(c => c.Name == "Groceries").Select(c => c.Id).SingleAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static string NewAccount() => $"ACC-{Guid.NewGuid():N}"[..16];

    private async Task<HttpClient> SignedInAsync(string userName)
    {
        var client = _factory.CreateHttpsClient();
        await client.SignInAsync(userName);
        return client;
    }

    private Dictionary<string, string> ValidForm(string? account = null, string amount = "125.50") => new()
    {
        ["AccountId"] = account ?? NewAccount(),
        ["CounterpartyName"] = "Corner Shop",
        ["CategoryId"] = _groceries.ToString(),
        ["Amount"] = amount,
        ["Currency"] = "USD",
        ["TransactionDate"] = DateTime.UtcNow.AddHours(-1).ToString("yyyy-MM-dd'T'HH:mm"),
        ["Location"] = "US-NYC",
        ["Channel"] = "Online",
    };

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, Dictionary<string, string> form, string tokenPage)
    {
        form["__RequestVerificationToken"] = await client.GetAntiforgeryTokenAsync(tokenPage);
        return await client.PostAsync(path, new FormUrlEncodedContent(form));
    }

    /// <summary>Path of the Location header, whether the redirect was relative (MVC) or absolute (cookie middleware).</summary>
    private static string PathOf(HttpResponseMessage response)
    {
        var location = response.Headers.Location!;
        return location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
    }

    private Task<int> CountAsync(string account) =>
        WithDbAsync(db => db.Transactions.CountAsync(t => t.AccountId == account));

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    // ---- access ----
    [Theory]
    [InlineData("/Transactions")]
    [InlineData("/Transactions/Create")]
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
    public async Task Get_Create_IsLimitedToRolesThatMayAddTransactions(string user, bool allowed)
    {
        using var client = await SignedInAsync(user);

        var response = await client.GetAsync("/Transactions/Create");

        response.StatusCode.Should().Be(allowed ? HttpStatusCode.OK : HttpStatusCode.Redirect);
        if (!allowed)
        {
            PathOf(response).Should().Be("/Account/AccessDenied");
        }
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("analyst")]
    [InlineData("auditor")]
    public async Task Get_List_IsOpenToAllRoles(string user)
    {
        using var client = await SignedInAsync(user);

        var response = await client.GetAsync("/Transactions");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Get_List_NewTransactionLinkIsOnlyShownToRolesThatMayUseIt()
    {
        using var analyst = await SignedInAsync("analyst");
        using var auditor = await SignedInAsync("auditor");

        var analystHtml = await analyst.GetStringAsync("/Transactions");
        var auditorHtml = await auditor.GetStringAsync("/Transactions");

        analystHtml.Should().Contain("href=\"/Transactions/Create\"");
        auditorHtml.Should().NotContain("/Transactions/Create");
    }

    // ---- AC-T1: validation ----
    [Fact]
    public async Task Get_Create_ShowsTheFormWithAntiforgeryTokenAndCategories()
    {
        using var client = await SignedInAsync("analyst");

        var html = await client.GetStringAsync("/Transactions/Create");

        html.Should().Contain("__RequestVerificationToken").And.Contain("Groceries").And.Contain("name=\"Amount\"");
        html.Should().Contain("<option value=\"Online\"");
    }

    [Fact]
    public async Task Post_Create_AllFieldsEmpty_ShowsInlineErrorsAndSavesNothing()
    {
        using var client = await SignedInAsync("analyst");
        var form = new Dictionary<string, string>();

        var response = await PostAsync(client, "/Transactions/Create", form, "/Transactions/Create");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (var message in new[] { "Enter the account id.", "Choose a category.", "Enter the amount.", "Enter the transaction date and time.", "Enter the location.", "Choose a channel." })
        {
            html.Should().Contain(message);
        }
    }

    [Theory]
    [InlineData("Amount", "0", "Amount must be greater than zero.")]
    [InlineData("Amount", "-5", "Amount must be greater than zero.")]
    [InlineData("Amount", "10.005", "Amount can have at most two decimal places.")]
    [InlineData("Amount", "abc", "Enter a valid amount.")]
    [InlineData("Currency", "US", "Currency must be a three-letter code, for example USD.")]
    [InlineData("Currency", "U$D", "Currency must be a three-letter code, for example USD.")]
    [InlineData("Channel", "Carrier pigeon", "Choose a channel.")]
    [InlineData("CategoryId", "999999", "Choose a valid, active category.")]
    [InlineData("TransactionDate", "not-a-date", "Enter a valid date and time.")]
    public async Task Post_Create_InvalidField_ShowsItsMessageAndSavesNothing(string field, string value, string message)
    {
        using var client = await SignedInAsync("analyst");
        var account = NewAccount();
        var form = ValidForm(account);
        form[field] = value;

        var response = await PostAsync(client, "/Transactions/Create", form, "/Transactions/Create");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        WebUtility.HtmlDecode(html).Should().Contain(message);
        (await CountAsync(account)).Should().Be(0);
    }

    [Fact]
    public async Task Post_Create_DateInTheFuture_IsRejected()
    {
        using var client = await SignedInAsync("analyst");
        var account = NewAccount();
        var form = ValidForm(account);
        form["TransactionDate"] = DateTime.UtcNow.AddDays(2).ToString("yyyy-MM-dd'T'HH:mm");

        var response = await PostAsync(client, "/Transactions/Create", form, "/Transactions/Create");

        (await response.Content.ReadAsStringAsync()).Should().Contain("The transaction date cannot be in the future.");
        (await CountAsync(account)).Should().Be(0);
    }

    [Theory]
    [InlineData("AccountId", 51)]
    [InlineData("CounterpartyName", 201)]
    [InlineData("Location", 101)]
    public async Task Post_Create_TooLongText_IsRejected(string field, int length)
    {
        using var client = await SignedInAsync("analyst");
        var account = NewAccount();
        var form = ValidForm(account);
        form[field] = new string('x', length);

        var response = await PostAsync(client, "/Transactions/Create", form, "/Transactions/Create");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("too long");
        (await CountAsync(account)).Should().Be(0);
    }

    [Fact]
    public async Task Post_Create_InvalidInput_KeepsWhatTheUserTypedAndEncodesIt()
    {
        using var client = await SignedInAsync("analyst");
        var form = ValidForm();
        form["Amount"] = "0";
        form["CounterpartyName"] = "<script>alert(1)</script>";

        var response = await PostAsync(client, "/Transactions/Create", form, "/Transactions/Create");
        var html = await response.Content.ReadAsStringAsync();

        html.Should().NotContain("<script>alert(1)</script>").And.Contain("&lt;script&gt;alert(1)&lt;/script&gt;");
    }

    // ---- AC-T2: save, analyse, report ----
    [Fact]
    public async Task Post_Create_ValidCleanTransaction_IsSavedAndTheUserSeesTheResult()
    {
        using var client = await SignedInAsync("analyst");
        var account = NewAccount();

        var response = await PostAsync(client, "/Transactions/Create", ValidForm(account), "/Transactions/Create");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        PathOf(response).Should().MatchRegex("^/Transactions/\\d+$");
        (await CountAsync(account)).Should().Be(1);
        var html = await client.GetStringAsync(PathOf(response));
        html.Should().Contain("Transaction saved").And.Contain("no rules were triggered");
        html.Should().Contain("125.50");
    }

    [Fact]
    public async Task Post_Create_ValidFlaggedTransaction_ReportsTheRiskResult()
    {
        using var client = await SignedInAsync("analyst");

        var response = await PostAsync(client, "/Transactions/Create", ValidForm(amount: "15000.00"), "/Transactions/Create");
        var html = await client.GetStringAsync(PathOf(response));

        html.Should().Contain("Transaction saved").And.Contain("Medium risk").And.Contain("score 40").And.Contain("1 rule triggered");
        html.Should().Contain("large-amount threshold");
    }

    [Fact]
    public async Task Post_Create_CurrencyIsStoredUpperCase()
    {
        using var client = await SignedInAsync("admin");
        var account = NewAccount();
        var form = ValidForm(account);
        form["Currency"] = "eur";

        await PostAsync(client, "/Transactions/Create", form, "/Transactions/Create");

        (await WithDbAsync(db => db.Transactions.Where(t => t.AccountId == account).Select(t => t.Currency).SingleAsync())).Should().Be("EUR");
    }

    [Fact]
    public async Task Post_Create_AuditorIsForbiddenAndNothingIsSaved()
    {
        using var client = await SignedInAsync("auditor");
        var account = NewAccount();
        var form = ValidForm(account);
        // The auditor cannot load the form, so borrow a token from a page they can open.
        form["__RequestVerificationToken"] = await client.GetAntiforgeryTokenAsync("/Transactions");

        var response = await client.PostAsync("/Transactions/Create", new FormUrlEncodedContent(form));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        PathOf(response).Should().Be("/Account/AccessDenied");
        (await CountAsync(account)).Should().Be(0);
    }

    [Fact]
    public async Task Post_Create_WithoutAntiforgeryToken_Returns400()
    {
        using var client = await SignedInAsync("analyst");

        var response = await client.PostAsync("/Transactions/Create", new FormUrlEncodedContent(ValidForm()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- detail and re-run ----
    [Fact]
    public async Task Get_Details_Unknown_Returns404()
    {
        using var client = await SignedInAsync("analyst");

        (await client.GetAsync("/Transactions/999999")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Get_Details_ShowsFlagsWithReasonsAndEncodesUserText()
    {
        using var client = await SignedInAsync("analyst");
        var form = ValidForm(amount: "20000.00");
        form["CounterpartyName"] = "<b>Evil & Co</b>";
        var created = await PostAsync(client, "/Transactions/Create", form, "/Transactions/Create");

        var html = await client.GetStringAsync(PathOf(created));

        html.Should().Contain("Large amount").And.Contain("large-amount threshold");
        html.Should().Contain("&lt;b&gt;Evil &amp; Co&lt;/b&gt;").And.NotContain("<b>Evil");
        html.Should().Contain("Investigation").And.Contain("New");
    }

    [Fact]
    public async Task Post_Rerun_Analyst_RegeneratesWithoutDuplicatingFlags()
    {
        using var client = await SignedInAsync("analyst");
        var created = await PostAsync(client, "/Transactions/Create", ValidForm(amount: "20000.00"), "/Transactions/Create");
        var path = PathOf(created);
        var id = int.Parse(Regex.Match(path, "\\d+$").Value);

        var response = await PostAsync(client, $"{path}/Rerun", new Dictionary<string, string>(), path);
        var html = await client.GetStringAsync(PathOf(response));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        html.Should().Contain("Rules re-run");
        (await WithDbAsync(db => db.Flags.CountAsync(f => f.TransactionId == id))).Should().Be(1);
    }

    [Fact]
    public async Task Post_Rerun_Auditor_IsForbidden()
    {
        using var analyst = await SignedInAsync("analyst");
        var created = await PostAsync(analyst, "/Transactions/Create", ValidForm(amount: "20000.00"), "/Transactions/Create");
        var path = PathOf(created);
        using var auditor = await SignedInAsync("auditor");
        var form = new Dictionary<string, string> { ["__RequestVerificationToken"] = await auditor.GetAntiforgeryTokenAsync(path) };

        var response = await auditor.PostAsync($"{path}/Rerun", new FormUrlEncodedContent(form));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        PathOf(response).Should().Be("/Account/AccessDenied");
    }

    [Fact]
    public async Task Get_Details_RerunButtonIsOnlyShownToRolesThatMayUseIt()
    {
        using var analyst = await SignedInAsync("analyst");
        var created = await PostAsync(analyst, "/Transactions/Create", ValidForm(), "/Transactions/Create");
        var path = PathOf(created);
        using var auditor = await SignedInAsync("auditor");

        (await analyst.GetStringAsync(path)).Should().Contain($"{path}/Rerun");
        (await auditor.GetStringAsync(path)).Should().NotContain("/Rerun");
    }

    // ---- AC-T3: list screen ----
    [Fact]
    public async Task Get_List_FiltersSortsAndPaginatesFromTheQueryString()
    {
        using var client = await SignedInAsync("analyst");
        var account = NewAccount();
        for (var i = 1; i <= 3; i++)
        {
            await PostAsync(client, "/Transactions/Create", ValidForm(account, $"{i}0.00"), "/Transactions/Create");
        }

        var html = await client.GetStringAsync($"/Transactions?search={account}&sort=AmountAsc&pageSize=2&page=2");

        html.Should().Contain("30.00").And.NotContain("10.00");
        html.Should().Contain("aria-label=\"Pagination\"");
    }

    [Fact]
    public async Task Get_List_ShowsRiskAsTextAndAnEmptyState()
    {
        using var client = await SignedInAsync("analyst");
        var account = NewAccount();
        await PostAsync(client, "/Transactions/Create", ValidForm(account, "20000.00"), "/Transactions/Create");

        var flagged = await client.GetStringAsync($"/Transactions?search={account}");
        var none = await client.GetStringAsync("/Transactions?search=no-such-account-zzz");

        flagged.Should().Contain("risk-badge").And.Contain(">Medium<");
        none.Should().Contain("No transactions match");
    }

    [Fact]
    public async Task Get_List_BadQueryValues_FallBackToDefaultsInsteadOfFailing()
    {
        using var client = await SignedInAsync("analyst");

        var response = await client.GetAsync("/Transactions?page=abc&sort=bogus&risk=99&minAmount=x&from=notadate&pageSize=-1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Get_List_SearchTextIsEncodedWhenEchoedBack()
    {
        using var client = await SignedInAsync("analyst");

        var html = await client.GetStringAsync("/Transactions?search=%22%3E%3Cscript%3Ealert(1)%3C/script%3E");

        html.Should().NotContain("<script>alert(1)</script>");
    }
}
