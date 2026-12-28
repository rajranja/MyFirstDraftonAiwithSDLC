using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Core.Investigations;
using SampleApp.Core.Transactions;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Investigations;

public sealed class InvestigationServiceTests : IClassFixture<AuthAppFactory>, IAsyncLifetime
{
    private readonly AuthAppFactory _factory;
    private int _groceries;
    private int _analystId;
    private int _auditorId;

    public InvestigationServiceTests(AuthAppFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        _groceries = await WithDbAsync(db => db.Categories.Where(c => c.Name == "Groceries").Select(c => c.Id).SingleAsync());
        _analystId = await WithDbAsync(db => db.Users.Where(u => u.UserName == "analyst").Select(u => u.Id).SingleAsync());
        _auditorId = await WithDbAsync(db => db.Users.Where(u => u.UserName == "auditor").Select(u => u.Id).SingleAsync());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static string NewAccount() => $"ACC-{Guid.NewGuid():N}"[..16];

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<T> WithServiceAsync<T>(Func<IInvestigationService, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IInvestigationService>());
    }

    /// <summary>Creates a flagged transaction (via the real service) and returns its investigation id.</summary>
    private async Task<int> CreateInvestigationAsync(string? account = null, long amountMinor = 2_000_000)
    {
        account ??= NewAccount();
        await using var scope = _factory.Services.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<ITransactionService>().CreateAsync(
            new NewTransaction(account, "Shop", _groceries, amountMinor, "USD", DateTime.UtcNow.AddHours(-1), "US-NYC", "Online"),
            _analystId, CancellationToken.None);
        created!.IsClean.Should().BeFalse("the helper needs a flagged transaction");
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Investigations.Where(i => i.TransactionId == created.TransactionId).Select(i => i.Id).SingleAsync();
    }

    private Task<PagedResult<InvestigationListItem>> ListAsync(InvestigationListQuery query) =>
        WithServiceAsync(s => s.ListAsync(query, CancellationToken.None));

    private Task<InvestigationActionResult> ChangeAsync(int id, InvestigationStatus current, InvestigationStatus target, int? userId = null) =>
        WithServiceAsync(s => s.ChangeStatusAsync(id, current, target, userId ?? _analystId, CancellationToken.None));

    // ---- AC-I1: the queue ----
    [Fact]
    public async Task ListAsync_FlaggedTransaction_AppearsWithRiskAndStatusNew()
    {
        var account = NewAccount();
        var id = await CreateInvestigationAsync(account);

        var all = await ListAsync(new InvestigationListQuery { PageSize = InvestigationListQuery.MaxPageSize });

        var item = all.Items.Should().ContainSingle(i => i.Id == id).Subject;
        item.Status.Should().Be(InvestigationStatus.New);
        item.RiskLevel.Should().Be(RiskLevel.Medium);
        item.RiskScore.Should().Be(40);
        item.AccountId.Should().Be(account);
        item.AmountMinor.Should().Be(2_000_000);
        item.FlagCount.Should().Be(1);
        item.NoteCount.Should().Be(0);
        item.AssignedTo.Should().BeNull();
    }

    [Fact]
    public async Task ListAsync_DefaultSort_IsRiskScoreDescendingThenMostRecentlyUpdated()
    {
        var account = NewAccount();
        // 40 points (large) and 40 + 20 = 60 points (large + high-risk location) on the same account.
        var lower = await CreateInvestigationAsync(account, 2_000_000);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ITransactionService>().CreateAsync(
                new NewTransaction(account, "Shop", _groceries, 2_000_000, "USD", DateTime.UtcNow.AddHours(-1), "XX-OFFSHORE", "Online"),
                _analystId, CancellationToken.None);
        }

        var items = (await ListAsync(new InvestigationListQuery { PageSize = InvestigationListQuery.MaxPageSize }))
            .Items.Where(i => i.AccountId == account).ToList();

        items.Should().HaveCount(2);
        items.Select(i => i.RiskScore).Should().BeInDescendingOrder();
        items[0].RiskScore.Should().Be(60);
        items[0].RiskLevel.Should().Be(RiskLevel.High);
        items[1].Id.Should().Be(lower);
    }

    [Fact]
    public async Task ListAsync_FiltersByStatusRiskAndAssignee()
    {
        var a = await CreateInvestigationAsync();
        var b = await CreateInvestigationAsync();
        await ChangeAsync(b, InvestigationStatus.New, InvestigationStatus.InReview);
        await WithServiceAsync(s => s.AssignToAsync(b, _analystId, CancellationToken.None));
        var big = new InvestigationListQuery { PageSize = InvestigationListQuery.MaxPageSize };

        var inReview = await ListAsync(big with { Status = InvestigationStatus.InReview });
        var mine = await ListAsync(big with { AssigneeId = _analystId });
        var unassigned = await ListAsync(big with { UnassignedOnly = true });
        var high = await ListAsync(big with { Risk = RiskLevel.High });

        inReview.Items.Select(i => i.Id).Should().Contain(b).And.NotContain(a);
        mine.Items.Select(i => i.Id).Should().Contain(b).And.NotContain(a);
        mine.Items.Single(i => i.Id == b).AssignedTo.Should().Be("Fran Analyst");
        unassigned.Items.Select(i => i.Id).Should().Contain(a).And.NotContain(b);
        high.Items.Select(i => i.Id).Should().NotContain(new[] { a, b });
    }

    [Fact]
    public async Task ListAsync_PaginatesAndClampsPageAndPageSize()
    {
        for (var i = 0; i < 3; i++)
        {
            await CreateInvestigationAsync();
        }

        var page1 = await ListAsync(new InvestigationListQuery { PageSize = 2, Page = 1 });
        var clamped = await ListAsync(new InvestigationListQuery { PageSize = 100_000, Page = -4 });

        page1.Items.Should().HaveCount(2);
        page1.TotalPages.Should().BeGreaterThanOrEqualTo(2);
        clamped.PageSize.Should().Be(InvestigationListQuery.MaxPageSize);
        clamped.Page.Should().Be(1);
    }

    [Fact]
    public async Task ListAsync_ReadsDoNotTrackEntities()
    {
        await CreateInvestigationAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await scope.ServiceProvider.GetRequiredService<IInvestigationService>().ListAsync(new InvestigationListQuery(), CancellationToken.None);

        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task ListAsync_InvestigationWhoseTransactionIsNowCleanShowsNoRiskLevel()
    {
        var id = await CreateInvestigationAsync();
        await WithDbAsync(async db =>
        {
            var inv = await db.Investigations.Include(i => i.Transaction).ThenInclude(t => t!.Flags).SingleAsync(i => i.Id == id);
            db.Flags.RemoveRange(inv.Transaction!.Flags);
            inv.RiskScore = 0;
            inv.RiskLevel = RiskLevel.Low;
            await db.SaveChangesAsync();
            return 0;
        });

        var item = (await ListAsync(new InvestigationListQuery { PageSize = InvestigationListQuery.MaxPageSize })).Items.Single(i => i.Id == id);

        item.RiskLevel.Should().BeNull();
        item.FlagCount.Should().Be(0);
    }

    // ---- detail ----
    [Fact]
    public async Task GetAsync_ReturnsTransactionFlagsNotesAndHistory()
    {
        var id = await CreateInvestigationAsync();
        await WithServiceAsync(s => s.AddNoteAsync(id, "first", _analystId, CancellationToken.None));
        await WithServiceAsync(s => s.AddNoteAsync(id, "second", _analystId, CancellationToken.None));
        await ChangeAsync(id, InvestigationStatus.New, InvestigationStatus.InReview);

        var detail = await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None));

        detail.Should().NotBeNull();
        detail!.Category.Should().Be("Groceries");
        detail.Flags.Should().ContainSingle().Which.RuleName.Should().Be("Large amount");
        detail.Notes.Select(n => n.Text).Should().Equal("second", "first"); // newest first
        detail.Notes[0].Author.Should().Be("Fran Analyst");
        detail.History.Should().ContainSingle().Which.Should().Match<StatusChangeItem>(h =>
            h.From == InvestigationStatus.New && h.To == InvestigationStatus.InReview && h.ChangedBy == "Fran Analyst");
        detail.Status.Should().Be(InvestigationStatus.InReview);
    }

    [Fact]
    public async Task GetAsync_Unknown_ReturnsNull()
    {
        (await WithServiceAsync(s => s.GetAsync(999_999, CancellationToken.None))).Should().BeNull();
    }

    // ---- AC-I2: notes ----
    [Fact]
    public async Task AddNoteAsync_SavesTrimmedTextWithAuthorAndTime()
    {
        var id = await CreateInvestigationAsync();
        var before = DateTime.UtcNow.AddSeconds(-5);

        var result = await WithServiceAsync(s => s.AddNoteAsync(id, "  Called the customer.  ", _analystId, CancellationToken.None));

        result.Should().Be(InvestigationActionResult.Success);
        var note = await WithDbAsync(db => db.Notes.SingleAsync(n => n.InvestigationId == id));
        note.Text.Should().Be("Called the customer.");
        note.AuthorUserId.Should().Be(_analystId);
        note.CreatedUtc.Should().BeAfter(before).And.BeBefore(DateTime.UtcNow.AddSeconds(5));
        note.CreatedUtc.Kind.Should().Be(DateTimeKind.Utc);
        var touched = await WithDbAsync(db => db.Investigations.Where(i => i.Id == id).Select(i => i.UpdatedUtc).SingleAsync());
        touched.Should().BeOnOrAfter(note.CreatedUtc.AddSeconds(-1));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AddNoteAsync_BlankText_IsInvalidAndSavesNothing(string text)
    {
        var id = await CreateInvestigationAsync();

        var result = await WithServiceAsync(s => s.AddNoteAsync(id, text, _analystId, CancellationToken.None));

        result.Should().Be(InvestigationActionResult.InvalidInput);
        (await WithDbAsync(db => db.Notes.CountAsync(n => n.InvestigationId == id))).Should().Be(0);
    }

    [Fact]
    public async Task AddNoteAsync_TextLongerThanTheLimit_IsInvalidButExactlyTheLimitIsFine()
    {
        var id = await CreateInvestigationAsync();

        var tooLong = await WithServiceAsync(s => s.AddNoteAsync(id, new string('x', IInvestigationService.MaxNoteLength + 1), _analystId, CancellationToken.None));
        var exact = await WithServiceAsync(s => s.AddNoteAsync(id, new string('x', IInvestigationService.MaxNoteLength), _analystId, CancellationToken.None));

        tooLong.Should().Be(InvestigationActionResult.InvalidInput);
        exact.Should().Be(InvestigationActionResult.Success);
        (await WithDbAsync(db => db.Notes.CountAsync(n => n.InvestigationId == id))).Should().Be(1);
    }

    [Fact]
    public async Task AddNoteAsync_UnknownInvestigation_IsNotFound()
    {
        (await WithServiceAsync(s => s.AddNoteAsync(999_999, "hello", _analystId, CancellationToken.None))).Should().Be(InvestigationActionResult.NotFound);
    }

    // ---- AC-I3: status changes ----
    [Fact]
    public async Task ChangeStatusAsync_ValidTransition_UpdatesStatusAndRecordsFromToUserAndTime()
    {
        var id = await CreateInvestigationAsync();
        var before = DateTime.UtcNow.AddSeconds(-5);

        var result = await ChangeAsync(id, InvestigationStatus.New, InvestigationStatus.InReview);

        result.Should().Be(InvestigationActionResult.Success);
        (await WithDbAsync(db => db.Investigations.Where(i => i.Id == id).Select(i => i.Status).SingleAsync())).Should().Be(InvestigationStatus.InReview);
        var change = await WithDbAsync(db => db.StatusChanges.SingleAsync(c => c.InvestigationId == id));
        change.FromStatus.Should().Be(InvestigationStatus.New);
        change.ToStatus.Should().Be(InvestigationStatus.InReview);
        change.ChangedByUserId.Should().Be(_analystId);
        change.ChangedUtc.Should().BeAfter(before).And.BeBefore(DateTime.UtcNow.AddSeconds(5));
    }

    [Theory]
    [InlineData(InvestigationStatus.Closed)]
    [InlineData(InvestigationStatus.ConfirmedFraud)]
    [InlineData(InvestigationStatus.New)]
    [InlineData((InvestigationStatus)99)]
    public async Task ChangeStatusAsync_InvalidTransition_IsRejectedAndNothingChanges(InvestigationStatus target)
    {
        var id = await CreateInvestigationAsync();

        var result = await ChangeAsync(id, InvestigationStatus.New, target);

        result.Should().Be(InvestigationActionResult.InvalidTransition);
        (await WithDbAsync(db => db.Investigations.Where(i => i.Id == id).Select(i => i.Status).SingleAsync())).Should().Be(InvestigationStatus.New);
        (await WithDbAsync(db => db.StatusChanges.CountAsync(c => c.InvestigationId == id))).Should().Be(0);
    }

    [Fact]
    public async Task ChangeStatusAsync_StatusChangedByAnotherUserMeanwhile_IsStaleAndNothingChanges()
    {
        var id = await CreateInvestigationAsync();
        await ChangeAsync(id, InvestigationStatus.New, InvestigationStatus.InReview);

        // A second analyst still looking at the old page (status New) tries New -> InReview again.
        var result = await ChangeAsync(id, InvestigationStatus.New, InvestigationStatus.InReview);

        result.Should().Be(InvestigationActionResult.StaleStatus);
        (await WithDbAsync(db => db.StatusChanges.CountAsync(c => c.InvestigationId == id))).Should().Be(1);
    }

    [Fact]
    public async Task ChangeStatusAsync_FullWorkflowToClosedAndReopened_KeepsAnOrderedHistory()
    {
        var id = await CreateInvestigationAsync();
        await ChangeAsync(id, InvestigationStatus.New, InvestigationStatus.InReview);
        await ChangeAsync(id, InvestigationStatus.InReview, InvestigationStatus.Escalated);
        await ChangeAsync(id, InvestigationStatus.Escalated, InvestigationStatus.ConfirmedFraud);
        await ChangeAsync(id, InvestigationStatus.ConfirmedFraud, InvestigationStatus.Closed);
        await ChangeAsync(id, InvestigationStatus.Closed, InvestigationStatus.InReview);

        var detail = await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None));

        detail!.History.Select(h => h.To).Should().Equal(
            InvestigationStatus.InReview, InvestigationStatus.Escalated, InvestigationStatus.ConfirmedFraud,
            InvestigationStatus.Closed, InvestigationStatus.InReview);
        detail.History.Select(h => h.ChangedUtc).Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task ChangeStatusAsync_Unknown_IsNotFound()
    {
        (await ChangeAsync(999_999, InvestigationStatus.New, InvestigationStatus.InReview)).Should().Be(InvestigationActionResult.NotFound);
    }

    // ---- assignment ----
    [Fact]
    public async Task AssignToAsync_SetsTheAssigneeAndReleaseClearsItOnlyForTheAssignee()
    {
        var id = await CreateInvestigationAsync();

        var assigned = await WithServiceAsync(s => s.AssignToAsync(id, _analystId, CancellationToken.None));
        var foreignRelease = await WithServiceAsync(s => s.ReleaseAsync(id, _auditorId, CancellationToken.None));
        var stillAssigned = await WithDbAsync(db => db.Investigations.Where(i => i.Id == id).Select(i => i.AssignedToUserId).SingleAsync());
        var release = await WithServiceAsync(s => s.ReleaseAsync(id, _analystId, CancellationToken.None));
        var cleared = await WithDbAsync(db => db.Investigations.Where(i => i.Id == id).Select(i => i.AssignedToUserId).SingleAsync());

        assigned.Should().Be(InvestigationActionResult.Success);
        foreignRelease.Should().Be(InvestigationActionResult.NotAssignedToCaller);
        stillAssigned.Should().Be(_analystId);
        release.Should().Be(InvestigationActionResult.Success);
        cleared.Should().BeNull();
    }

    [Fact]
    public async Task AssignToAsync_UnknownInvestigation_IsNotFound()
    {
        (await WithServiceAsync(s => s.AssignToAsync(999_999, _analystId, CancellationToken.None))).Should().Be(InvestigationActionResult.NotFound);
        (await WithServiceAsync(s => s.ReleaseAsync(999_999, _analystId, CancellationToken.None))).Should().Be(InvestigationActionResult.NotFound);
    }

    [Fact]
    public async Task GetAssigneesAsync_ListsActiveFraudAnalystsOnly()
    {
        var inactive = await _factory.CreateUserAsync(UserRole.FraudAnalyst, active: false);

        var assignees = await WithServiceAsync(s => s.GetAssigneesAsync(CancellationToken.None));

        assignees.Select(a => a.DisplayName).Should().Contain("Fran Analyst").And.NotContain("Avery Auditor").And.NotContain("Alex Admin");
        var inactiveId = await WithDbAsync(db => db.Users.Where(u => u.UserName == inactive).Select(u => u.Id).SingleAsync());
        assignees.Select(a => a.Id).Should().NotContain(inactiveId);
    }
}
