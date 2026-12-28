using System.Net;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Core.Investigations;
using SampleApp.Core.Transactions;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Investigations;

public sealed class InvestigationsHttpTests : IClassFixture<AuthAppFactory>, IAsyncLifetime
{
    private readonly AuthAppFactory _factory;
    private int _groceries;
    private int _analystId;

    public InvestigationsHttpTests(AuthAppFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        _groceries = await WithDbAsync(db => db.Categories.Where(c => c.Name == "Groceries").Select(c => c.Id).SingleAsync());
        _analystId = await WithDbAsync(db => db.Users.Where(u => u.UserName == "analyst").Select(u => u.Id).SingleAsync());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static string NewAccount() => $"ACC-{Guid.NewGuid():N}"[..16];

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<HttpClient> SignedInAsync(string userName)
    {
        var client = _factory.CreateHttpsClient();
        await client.SignInAsync(userName);
        return client;
    }

    private async Task<(int InvestigationId, int TransactionId, string Account)> CreateInvestigationAsync(long amountMinor = 2_000_000, string location = "US-NYC")
    {
        var account = NewAccount();
        await using var scope = _factory.Services.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<ITransactionService>().CreateAsync(
            new NewTransaction(account, "Corner Shop", _groceries, amountMinor, "USD", DateTime.UtcNow.AddHours(-1), location, "Online"),
            _analystId, CancellationToken.None);
        var id = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Investigations.Where(i => i.TransactionId == created!.TransactionId).Select(i => i.Id).SingleAsync();
        return (id, created!.TransactionId, account);
    }

    private async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, Dictionary<string, string>? form = null, string? tokenPage = null)
    {
        form ??= new Dictionary<string, string>();
        form["__RequestVerificationToken"] = await client.GetAntiforgeryTokenAsync(tokenPage ?? path.Replace("/Notes", string.Empty).Replace("/Status", string.Empty).Replace("/Assign", string.Empty).Replace("/Release", string.Empty));
        return await client.PostAsync(path, new FormUrlEncodedContent(form));
    }

    private static string PathOf(HttpResponseMessage response)
    {
        var location = response.Headers.Location!;
        return location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
    }

    private Task<Investigation> LoadAsync(int id) =>
        WithDbAsync(db => db.Investigations.Include(i => i.Notes).Include(i => i.StatusChanges).SingleAsync(i => i.Id == id));

    private async Task AddNoteDirectAsync(int id, string text)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IInvestigationService>().AddNoteAsync(id, text, _analystId, CancellationToken.None);
    }

    private async Task ChangeStatusDirectAsync(int id, InvestigationStatus from, InvestigationStatus to)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IInvestigationService>().ChangeStatusAsync(id, from, to, _analystId, CancellationToken.None);
    }

    // ---- access (AC-A1, AC-A3, AC-I2, AC-I4) ----
    [Theory]
    [InlineData("/Investigations")]
    [InlineData("/Investigations/1")]
    public async Task Get_Anonymous_RedirectsToSignIn(string path)
    {
        using var client = _factory.CreateHttpsClient();

        var response = await client.SendAsync(HttpAuthExtensions.Html(HttpMethod.Get, path));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        PathOf(response).Should().Be("/Account/Login");
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("analyst")]
    [InlineData("auditor")]
    public async Task Get_QueueAndDetail_AreOpenToAllRoles(string user)
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync(user);

        (await client.GetAsync("/Investigations")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync($"/Investigations/{id}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("admin", "Notes", "Text=sneaky")]
    [InlineData("auditor", "Notes", "Text=sneaky")]
    [InlineData("admin", "Status", "NewStatus=InReview&CurrentStatus=New")]
    [InlineData("auditor", "Status", "NewStatus=InReview&CurrentStatus=New")]
    [InlineData("admin", "Assign", "")]
    [InlineData("auditor", "Assign", "")]
    [InlineData("admin", "Release", "")]
    [InlineData("auditor", "Release", "")]
    public async Task Post_Actions_AreForbiddenForAdminAndAuditorAndChangeNothing(string user, string action, string body)
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync(user);
        var form = body.Length == 0
            ? new Dictionary<string, string>()
            : body.Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]);

        var response = await PostAsync(client, $"/Investigations/{id}/{action}", form, tokenPage: "/Investigations");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        PathOf(response).Should().Be("/Account/AccessDenied");
        var inv = await LoadAsync(id);
        inv.Notes.Should().BeEmpty();
        inv.StatusChanges.Should().BeEmpty();
        inv.Status.Should().Be(InvestigationStatus.New);
        inv.AssignedToUserId.Should().BeNull();
    }

    [Fact]
    public async Task Post_WithoutAntiforgeryToken_Returns400()
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("analyst");

        var response = await client.PostAsync($"/Investigations/{id}/Notes", new FormUrlEncodedContent(new Dictionary<string, string> { ["Text"] = "x" }));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LoadAsync(id)).Notes.Should().BeEmpty();
    }

    [Fact]
    public async Task Get_Nav_ShowsInvestigationsToEveryRole()
    {
        foreach (var user in new[] { "admin", "analyst", "auditor" })
        {
            using var client = await SignedInAsync(user);

            (await client.GetStringAsync("/Investigations")).Should().Contain("href=\"/Investigations\"");
        }
    }

    // ---- AC-I1: the queue ----
    [Fact]
    public async Task Get_Queue_ShowsAFlaggedTransactionWithRiskAndStatusNewAndALinkToIt()
    {
        var (id, _, account) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("auditor");

        var html = await client.GetStringAsync("/Investigations?pageSize=100");

        html.Should().Contain(account);
        html.Should().Contain($"href=\"/Investigations/{id}\"");
        html.Should().Contain("risk-badge").And.Contain(">Medium<");
        html.Should().Contain("status-badge").And.Contain(">New<");
        html.Should().Contain("20,000.00 USD");
    }

    [Fact]
    public async Task Get_Queue_DefaultOrderIsRiskDescending()
    {
        var account = NewAccount();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var tx = scope.ServiceProvider.GetRequiredService<ITransactionService>();
            await tx.CreateAsync(new NewTransaction(account, "S", _groceries, 2_000_000, "USD", DateTime.UtcNow.AddHours(-2), "US-NYC", "Online"), _analystId, CancellationToken.None);
            await tx.CreateAsync(new NewTransaction(account, "S", _groceries, 2_000_000, "USD", DateTime.UtcNow.AddHours(-1), "XX-OFFSHORE", "Online"), _analystId, CancellationToken.None);
        }

        using var client = await SignedInAsync("analyst");
        var html = await client.GetStringAsync($"/Investigations?pageSize=100");
        var rows = html.Split("<tr>").Where(r => r.Contains(account)).ToList();

        rows.Should().HaveCount(2);
        rows[0].Should().Contain(">High<");
        rows[1].Should().Contain(">Medium<");
    }

    [Fact]
    public async Task Get_Queue_FiltersByStatusRiskAndAssignee()
    {
        var a = await CreateInvestigationAsync();
        var b = await CreateInvestigationAsync();
        await ChangeStatusDirectAsync(b.InvestigationId, InvestigationStatus.New, InvestigationStatus.InReview);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IInvestigationService>().AssignToAsync(b.InvestigationId, _analystId, CancellationToken.None);
        }

        using var client = await SignedInAsync("analyst");
        var inReview = await client.GetStringAsync("/Investigations?status=InReview&pageSize=100");
        var unassigned = await client.GetStringAsync("/Investigations?assignee=unassigned&pageSize=100");
        var mine = await client.GetStringAsync($"/Investigations?assignee={_analystId}&pageSize=100");
        var high = await client.GetStringAsync("/Investigations?risk=High&pageSize=100");

        inReview.Should().Contain(b.Account).And.NotContain(a.Account);
        unassigned.Should().Contain(a.Account).And.NotContain(b.Account);
        mine.Should().Contain(b.Account).And.NotContain(a.Account);
        high.Should().NotContain(a.Account).And.NotContain(b.Account);
    }

    [Fact]
    public async Task Get_Queue_FilterFormListsStatusesRisksAndAnalysts()
    {
        using var client = await SignedInAsync("analyst");

        var html = await client.GetStringAsync("/Investigations");

        html.Should().Contain("name=\"status\"").And.Contain("name=\"risk\"").And.Contain("name=\"assignee\"");
        html.Should().Contain("Fran Analyst").And.Contain("Unassigned").And.Contain(">In review<");
    }

    [Fact]
    public async Task Get_Queue_NothingMatches_ShowsAnEmptyState()
    {
        using var client = await SignedInAsync("analyst");

        var html = await client.GetStringAsync("/Investigations?status=Closed&risk=High&assignee=unassigned");

        html.Should().Contain("No investigations match");
    }

    [Fact]
    public async Task Get_Queue_PaginatesAndKeepsTheFilterInPageLinks()
    {
        for (var i = 0; i < 3; i++)
        {
            await CreateInvestigationAsync();
        }

        using var client = await SignedInAsync("analyst");
        var html = await client.GetStringAsync("/Investigations?status=New&pageSize=2");

        html.Should().Contain("aria-label=\"Pagination\"");
        html.Should().MatchRegex("href=\"/Investigations\\?[^\"]*status=New[^\"]*page=2");
    }

    [Fact]
    public async Task Get_Queue_BadQueryValues_FallBackToDefaults()
    {
        using var client = await SignedInAsync("analyst");

        var response = await client.GetAsync("/Investigations?page=abc&sort=bogus&risk=99&status=zzz&assignee=%27%3B--&pageSize=-1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---- detail ----
    [Fact]
    public async Task Get_Detail_Unknown_Returns404()
    {
        using var client = await SignedInAsync("analyst");

        (await client.GetAsync("/Investigations/999999")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Get_Detail_ShowsTransactionFlagsRiskAndStatus()
    {
        var (id, transactionId, account) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("auditor");

        var html = await client.GetStringAsync($"/Investigations/{id}");

        html.Should().Contain(account).And.Contain("Corner Shop").And.Contain("Groceries").And.Contain("20,000.00 USD");
        html.Should().Contain("Large amount").And.Contain("large-amount threshold");
        html.Should().Contain(">Medium<").And.Contain("Score 40").And.Contain(">New<");
        html.Should().Contain($"href=\"/Transactions/{transactionId}\"");
    }

    [Fact]
    public async Task Get_Detail_AuditorAndAdminSeeNotesAndHistoryButNoControls()
    {
        var (id, _, _) = await CreateInvestigationAsync();
        await AddNoteDirectAsync(id, "Customer confirmed the purchase.");
        await ChangeStatusDirectAsync(id, InvestigationStatus.New, InvestigationStatus.InReview);

        foreach (var user in new[] { "auditor", "admin" })
        {
            using var client = await SignedInAsync(user);

            var html = await client.GetStringAsync($"/Investigations/{id}");

            html.Should().Contain("Customer confirmed the purchase.").And.Contain("Fran Analyst");
            html.Should().Contain("Status history");
            html.Should().MatchRegex(">New<.*?>In review<".Replace(".*?", "[\\s\\S]*?"));
            html.Should().NotContain($"/Investigations/{id}/Notes").And.NotContain($"/Investigations/{id}/Status")
                .And.NotContain($"/Investigations/{id}/Assign").And.NotContain("name=\"Text\"");
        }
    }

    [Fact]
    public async Task Get_Detail_AnalystSeesTheFormsAndOnlyTheAllowedNextStatuses()
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("analyst");

        var html = await client.GetStringAsync($"/Investigations/{id}");

        html.Should().Contain($"action=\"/Investigations/{id}/Notes\"").And.Contain($"action=\"/Investigations/{id}/Status\"")
            .And.Contain($"action=\"/Investigations/{id}/Assign\"");
        html.Should().Contain("<option value=\"InReview\"");
        html.Should().NotContain("<option value=\"Closed\"").And.NotContain("<option value=\"ConfirmedFraud\"");
        html.Should().Contain("name=\"CurrentStatus\" value=\"New\"");
    }

    [Fact]
    public async Task Get_TransactionDetail_LinksToItsInvestigation()
    {
        var (id, transactionId, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("analyst");

        var html = await client.GetStringAsync($"/Transactions/{transactionId}");

        html.Should().Contain($"href=\"/Investigations/{id}\"");
    }

    // ---- AC-I2: notes ----
    [Fact]
    public async Task Post_Note_Analyst_SavesItWithAuthorAndShowsItOnTheDetailPage()
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("analyst");

        var response = await PostAsync(client, $"/Investigations/{id}/Notes", new() { ["Text"] = "  Called the cardholder.  " }, $"/Investigations/{id}");
        var html = await client.GetStringAsync(PathOf(response));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        PathOf(response).Should().Be($"/Investigations/{id}");
        html.Should().Contain("Note added").And.Contain("Called the cardholder.").And.Contain("Fran Analyst");
        var note = (await LoadAsync(id)).Notes.Should().ContainSingle().Subject;
        note.Text.Should().Be("Called the cardholder.");
        note.AuthorUserId.Should().Be(_analystId);
    }

    [Theory]
    [InlineData("", "Enter a note.")]
    [InlineData("    ", "Enter a note.")]
    public async Task Post_Note_Blank_ShowsAnInlineErrorAndSavesNothing(string text, string message)
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("analyst");

        var response = await PostAsync(client, $"/Investigations/{id}/Notes", new() { ["Text"] = text }, $"/Investigations/{id}");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain(message);
        (await LoadAsync(id)).Notes.Should().BeEmpty();
    }

    [Fact]
    public async Task Post_Note_TooLong_IsRejectedAndKeepsWhatWasTyped()
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("analyst");
        var text = new string('x', IInvestigationService.MaxNoteLength + 1);

        var response = await PostAsync(client, $"/Investigations/{id}/Notes", new() { ["Text"] = text }, $"/Investigations/{id}");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Note is too long (maximum 2,000 characters).").And.Contain(text);
        (await LoadAsync(id)).Notes.Should().BeEmpty();
    }

    [Fact]
    public async Task Post_Note_TextIsEncodedWhenShown()
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("analyst");

        await PostAsync(client, $"/Investigations/{id}/Notes", new() { ["Text"] = "<script>alert(1)</script> & <b>bold</b>" }, $"/Investigations/{id}");
        var html = await client.GetStringAsync($"/Investigations/{id}");

        html.Should().NotContain("<script>alert(1)</script>").And.NotContain("<b>bold</b>");
        html.Should().Contain("&lt;script&gt;alert(1)&lt;/script&gt; &amp; &lt;b&gt;bold&lt;/b&gt;");
    }

    [Fact]
    public async Task Post_Note_UnknownInvestigation_Returns404()
    {
        using var client = await SignedInAsync("analyst");

        var response = await PostAsync(client, "/Investigations/999999/Notes", new() { ["Text"] = "x" }, "/Investigations");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---- AC-I3: status ----
    [Fact]
    public async Task Post_Status_ValidTransition_ChangesItAndRecordsHistory()
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("analyst");

        var response = await PostAsync(client, $"/Investigations/{id}/Status", new() { ["NewStatus"] = "InReview", ["CurrentStatus"] = "New" }, $"/Investigations/{id}");
        var html = await client.GetStringAsync(PathOf(response));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        html.Should().Contain("Status changed to In review");
        var inv = await LoadAsync(id);
        inv.Status.Should().Be(InvestigationStatus.InReview);
        var change = inv.StatusChanges.Should().ContainSingle().Subject;
        (change.FromStatus, change.ToStatus, change.ChangedByUserId).Should().Be((InvestigationStatus.New, InvestigationStatus.InReview, _analystId));
        html.Should().Contain("<option value=\"Escalated\"").And.NotContain("<option value=\"InReview\"");
    }

    [Fact]
    public async Task Post_Status_InvalidTransition_IsRejectedWithAMessageAndNothingChanges()
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("analyst");

        var response = await PostAsync(client, $"/Investigations/{id}/Status", new() { ["NewStatus"] = "Closed", ["CurrentStatus"] = "New" }, $"/Investigations/{id}");
        var html = await client.GetStringAsync(PathOf(response));

        html.Should().Contain("That status change is not allowed from New.");
        var inv = await LoadAsync(id);
        inv.Status.Should().Be(InvestigationStatus.New);
        inv.StatusChanges.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("bogus")]
    [InlineData("99")]
    public async Task Post_Status_MissingOrUnknownTarget_AsksToChooseAStatus(string value)
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("analyst");

        var response = await PostAsync(client, $"/Investigations/{id}/Status", new() { ["NewStatus"] = value, ["CurrentStatus"] = "New" }, $"/Investigations/{id}");
        var html = await client.GetStringAsync(PathOf(response));

        html.Should().Contain("Choose a status.");
        (await LoadAsync(id)).StatusChanges.Should().BeEmpty();
    }

    [Fact]
    public async Task Post_Status_PageWasStale_AsksToReloadAndChangesNothing()
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("analyst");
        await ChangeStatusDirectAsync(id, InvestigationStatus.New, InvestigationStatus.InReview); // someone else got there first

        var response = await PostAsync(client, $"/Investigations/{id}/Status", new() { ["NewStatus"] = "InReview", ["CurrentStatus"] = "New" }, $"/Investigations/{id}");
        var html = await client.GetStringAsync(PathOf(response));

        html.Should().Contain("changed by someone else");
        (await LoadAsync(id)).StatusChanges.Should().ContainSingle();
    }

    [Fact]
    public async Task Post_Status_UnknownInvestigation_Returns404()
    {
        using var client = await SignedInAsync("analyst");

        var response = await PostAsync(client, "/Investigations/999999/Status", new() { ["NewStatus"] = "InReview", ["CurrentStatus"] = "New" }, "/Investigations");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---- assignment ----
    [Fact]
    public async Task Post_Assign_AssignsToTheCallerAndReleaseClearsIt()
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var client = await SignedInAsync("analyst");

        var assign = await PostAsync(client, $"/Investigations/{id}/Assign", tokenPage: $"/Investigations/{id}");
        var afterAssign = await client.GetStringAsync(PathOf(assign));
        var assignedTo = (await LoadAsync(id)).AssignedToUserId;
        var release = await PostAsync(client, $"/Investigations/{id}/Release", tokenPage: $"/Investigations/{id}");
        var afterRelease = await client.GetStringAsync(PathOf(release));

        afterAssign.Should().Contain("assigned to you").And.Contain("Release");
        assignedTo.Should().Be(_analystId);
        afterRelease.Should().Contain("released");
        (await LoadAsync(id)).AssignedToUserId.Should().BeNull();
    }

    [Fact]
    public async Task Post_Release_ByAnotherAnalyst_IsRefused()
    {
        var (id, _, _) = await CreateInvestigationAsync();
        using var owner = await SignedInAsync("analyst");
        await PostAsync(owner, $"/Investigations/{id}/Assign", tokenPage: $"/Investigations/{id}");
        using var other = _factory.CreateHttpsClient();
        await other.SignInAsync(await _factory.CreateUserAsync(UserRole.FraudAnalyst));

        var response = await PostAsync(other, $"/Investigations/{id}/Release", tokenPage: $"/Investigations/{id}");
        var html = await other.GetStringAsync(PathOf(response));

        html.Should().Contain("not assigned to you");
        (await LoadAsync(id)).AssignedToUserId.Should().Be(_analystId);
    }
}
