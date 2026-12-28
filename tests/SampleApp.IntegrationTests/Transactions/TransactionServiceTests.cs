using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Core.Transactions;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Transactions;

public sealed class TransactionServiceTests : IClassFixture<AuthAppFactory>, IAsyncLifetime
{
    private readonly AuthAppFactory _factory;
    private int _groceries;
    private int _travel;
    private int _analystId;

    public TransactionServiceTests(AuthAppFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        _groceries = await WithDbAsync(db => db.Categories.Where(c => c.Name == "Groceries").Select(c => c.Id).SingleAsync());
        _travel = await WithDbAsync(db => db.Categories.Where(c => c.Name == "Travel").Select(c => c.Id).SingleAsync());
        _analystId = await WithDbAsync(db => db.Users.Where(u => u.UserName == "analyst").Select(u => u.Id).SingleAsync());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static string NewAccount() => $"ACC-{Guid.NewGuid():N}"[..16];

    private NewTransaction Tx(string? account = null, long amountMinor = 5_000, string location = "US-NYC",
        DateTime? whenUtc = null, string? counterparty = "Shop", int? categoryId = null) =>
        new(account ?? NewAccount(), counterparty, categoryId ?? _groceries, amountMinor, "USD",
            whenUtc ?? DateTime.UtcNow.AddMinutes(-5), location, "Online");

    private async Task<T> WithServiceAsync<T>(Func<ITransactionService, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ITransactionService>());
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<TransactionOutcome?> CreateAsync(NewTransaction tx) =>
        WithServiceAsync(s => s.CreateAsync(tx, _analystId, CancellationToken.None));

    private Task<TransactionOutcome?> RerunAsync(int id) =>
        WithServiceAsync(s => s.RerunRulesAsync(id, CancellationToken.None));

    private Task<PagedResult<TransactionListItem>> ListAsync(TransactionListQuery query) =>
        WithServiceAsync(s => s.ListAsync(query, CancellationToken.None));

    private Task SetRuleAsync(string code, Action<FraudRule> change) =>
        WithDbAsync(async db =>
        {
            var rule = await db.FraudRules.SingleAsync(r => r.Code == code);
            change(rule);
            await db.SaveChangesAsync();
            return 0;
        });

    private const string LargeAt1000 = """{"thresholdMinor":1000000}""";
    private const string LargeAt9000 = """{"thresholdMinor":9000000}""";

    // ---- AC-T2 / AC-I1: save, analyse, investigation ----
    [Fact]
    public async Task CreateAsync_CleanTransaction_IsSavedWithoutFlagsOrInvestigation()
    {
        var outcome = await CreateAsync(Tx());

        outcome.Should().NotBeNull();
        outcome!.IsClean.Should().BeTrue();
        outcome.Level.Should().BeNull();
        var saved = await WithDbAsync(db => db.Transactions.Include(t => t.Investigation).Include(t => t.Flags).SingleAsync(t => t.Id == outcome.TransactionId));
        saved.Source.Should().Be(TransactionSource.Manual);
        saved.CreatedByUserId.Should().Be(_analystId);
        saved.AmountMinor.Should().Be(5_000);
        saved.Investigation.Should().BeNull();
        saved.Flags.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_LargeAmount_FlagsItAndOpensANewInvestigation()
    {
        var outcome = await CreateAsync(Tx(amountMinor: 1_000_000));

        outcome!.FlagCount.Should().Be(1);
        outcome.Score.Should().Be(40);
        outcome.Level.Should().Be(RiskLevel.Medium); // 40 is at or above Medium (30) and below High (60)
        var saved = await WithDbAsync(db => db.Transactions.Include(t => t.Investigation).Include(t => t.Flags).SingleAsync(t => t.Id == outcome.TransactionId));
        saved.Flags.Should().ContainSingle().Which.Reason.Should().Contain("large-amount");
        saved.Investigation.Should().NotBeNull();
        saved.Investigation!.Status.Should().Be(InvestigationStatus.New);
        saved.Investigation.RiskScore.Should().Be(40);
        saved.Investigation.RiskLevel.Should().Be(RiskLevel.Medium);
    }

    [Fact]
    public async Task CreateAsync_UsesTheAccountsHistoryForRules()
    {
        var account = NewAccount();
        var now = DateTime.UtcNow.AddMinutes(-1);
        await CreateAsync(Tx(account, 7_700, whenUtc: now.AddMinutes(-4)));
        await CreateAsync(Tx(account, 7_700, whenUtc: now.AddMinutes(-3)));

        var third = await CreateAsync(Tx(account, 7_700, whenUtc: now));

        third!.FlagCount.Should().Be(1);
        (await WithDbAsync(db => db.Flags.Where(f => f.TransactionId == third.TransactionId).Select(f => f.Reason).SingleAsync()))
            .Should().Contain("identical transactions");
    }

    [Fact]
    public async Task CreateAsync_UnknownOrInactiveCategory_ReturnsNullAndSavesNothing()
    {
        var account = NewAccount();
        var inactiveId = await WithDbAsync(async db =>
        {
            var category = new TransactionCategory { Name = $"Inactive-{Guid.NewGuid():N}"[..20], IsActive = false };
            db.Categories.Add(category);
            await db.SaveChangesAsync();
            return category.Id;
        });

        var unknown = await CreateAsync(Tx(account, categoryId: 999_999));
        var inactive = await CreateAsync(Tx(account, categoryId: inactiveId));

        unknown.Should().BeNull();
        inactive.Should().BeNull();
        (await WithDbAsync(db => db.Transactions.CountAsync(t => t.AccountId == account))).Should().Be(0);
    }

    [Fact]
    public async Task CreateAsync_DisabledRule_DoesNotFire()
    {
        await SetRuleAsync("LARGE_AMOUNT", r => r.IsEnabled = false);
        try
        {
            var outcome = await CreateAsync(Tx(amountMinor: 5_000_000));

            outcome!.IsClean.Should().BeTrue();
        }
        finally
        {
            await SetRuleAsync("LARGE_AMOUNT", r => r.IsEnabled = true);
        }
    }

    // ---- AC-F4: re-run ----
    [Fact]
    public async Task RerunRulesAsync_Twice_DoesNotDuplicateFlags()
    {
        var created = await CreateAsync(Tx(amountMinor: 2_000_000));

        await RerunAsync(created!.TransactionId);
        var again = await RerunAsync(created.TransactionId);

        again!.FlagCount.Should().Be(1);
        (await WithDbAsync(db => db.Flags.CountAsync(f => f.TransactionId == created.TransactionId))).Should().Be(1);
        (await WithDbAsync(db => db.Investigations.CountAsync(i => i.TransactionId == created.TransactionId))).Should().Be(1);
    }

    [Fact]
    public async Task RerunRulesAsync_RuleParametersChanged_TakesEffectAndKeepsInvestigationProgress()
    {
        var created = await CreateAsync(Tx(amountMinor: 2_000_000));
        await WithDbAsync(async db =>
        {
            var inv = await db.Investigations.SingleAsync(i => i.TransactionId == created!.TransactionId);
            inv.Status = InvestigationStatus.InReview;
            await db.SaveChangesAsync();
            return 0;
        });
        await SetRuleAsync("LARGE_AMOUNT", r => r.ParametersJson = LargeAt9000);
        try
        {
            var outcome = await RerunAsync(created!.TransactionId);

            outcome!.IsClean.Should().BeTrue();
            (await WithDbAsync(db => db.Flags.CountAsync(f => f.TransactionId == created.TransactionId))).Should().Be(0);
            // The investigation (and its progress) is kept for the audit trail rather than deleted.
            var inv = await WithDbAsync(db => db.Investigations.SingleAsync(i => i.TransactionId == created.TransactionId));
            inv.Status.Should().Be(InvestigationStatus.InReview);
            inv.RiskScore.Should().Be(0);
        }
        finally
        {
            await SetRuleAsync("LARGE_AMOUNT", r => r.ParametersJson = LargeAt1000);
        }
    }

    [Fact]
    public async Task RerunRulesAsync_PreviouslyCleanNowFlagged_CreatesTheInvestigation()
    {
        await SetRuleAsync("LARGE_AMOUNT", r => r.ParametersJson = LargeAt9000);
        int id;
        try
        {
            id = (await CreateAsync(Tx(amountMinor: 2_000_000)))!.TransactionId;
        }
        finally
        {
            await SetRuleAsync("LARGE_AMOUNT", r => r.ParametersJson = LargeAt1000);
        }

        var outcome = await RerunAsync(id);

        outcome!.FlagCount.Should().Be(1);
        (await WithDbAsync(db => db.Investigations.CountAsync(i => i.TransactionId == id))).Should().Be(1);
    }

    [Fact]
    public async Task RerunRulesAsync_UnknownTransaction_ReturnsNull()
    {
        (await RerunAsync(999_999)).Should().BeNull();
    }

    // ---- AC-T3: list ----
    [Fact]
    public async Task ListAsync_FiltersByAccountSearchAndPaginates()
    {
        var account = NewAccount();
        for (var i = 0; i < 5; i++)
        {
            await CreateAsync(Tx(account, 1_000 + i, whenUtc: DateTime.UtcNow.AddHours(-i - 1), counterparty: $"Vendor{i}"));
        }

        var page1 = await ListAsync(new TransactionListQuery { Search = account, PageSize = 2, Page = 1 });
        var page3 = await ListAsync(new TransactionListQuery { Search = account, PageSize = 2, Page = 3 });

        page1.TotalCount.Should().Be(5);
        page1.TotalPages.Should().Be(3);
        page1.Items.Select(i => i.AmountMinor).Should().Equal(1_000, 1_001); // newest first
        page3.Items.Should().ContainSingle().Which.AmountMinor.Should().Be(1_004);
    }

    [Fact]
    public async Task ListAsync_SortByAmountAscending_OrdersByAmount()
    {
        var account = NewAccount();
        foreach (var amount in new long[] { 300, 100, 200 })
        {
            await CreateAsync(Tx(account, amount));
        }

        var result = await ListAsync(new TransactionListQuery { Search = account, Sort = TransactionSort.AmountAsc });

        result.Items.Select(i => i.AmountMinor).Should().Equal(100, 200, 300);
    }

    [Fact]
    public async Task ListAsync_FlaggedOnlyAndRiskFilter_ReturnOnlyMatching()
    {
        var account = NewAccount();
        await CreateAsync(Tx(account, 500));
        await CreateAsync(Tx(account, 1_500_000));

        var flagged = await ListAsync(new TransactionListQuery { Search = account, FlaggedOnly = true });
        var medium = await ListAsync(new TransactionListQuery { Search = account, Risk = RiskLevel.Medium });
        var high = await ListAsync(new TransactionListQuery { Search = account, Risk = RiskLevel.High });

        flagged.Items.Should().ContainSingle().Which.RiskLevel.Should().Be(RiskLevel.Medium);
        medium.Items.Should().ContainSingle();
        high.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task ListAsync_DateAmountAndCategoryFilters_Apply()
    {
        var account = NewAccount();
        var t0 = DateTime.UtcNow.AddDays(-10);
        await CreateAsync(Tx(account, 1_000, whenUtc: t0));
        await CreateAsync(Tx(account, 5_000, whenUtc: t0.AddDays(2), categoryId: _travel));
        await CreateAsync(Tx(account, 9_000, whenUtc: t0.AddDays(4)));

        var byDate = await ListAsync(new TransactionListQuery { Search = account, FromUtc = t0.AddDays(1), ToUtc = t0.AddDays(3) });
        var byAmount = await ListAsync(new TransactionListQuery { Search = account, MinAmountMinor = 5_000, MaxAmountMinor = 9_000 });
        var byCategory = await ListAsync(new TransactionListQuery { Search = account, CategoryId = _travel });

        byDate.Items.Should().ContainSingle().Which.AmountMinor.Should().Be(5_000);
        byAmount.Items.Should().HaveCount(2);
        byCategory.Items.Should().ContainSingle().Which.Category.Should().Be("Travel");
    }

    [Fact]
    public async Task ListAsync_PageSizeAndPageAreClamped()
    {
        var result = await ListAsync(new TransactionListQuery { Page = -5, PageSize = 100_000 });

        result.Page.Should().Be(1);
        result.PageSize.Should().Be(TransactionListQuery.MaxPageSize);
    }

    [Fact]
    public async Task ListAsync_SearchWithLikeWildcards_IsTreatedAsLiteralText()
    {
        var account = NewAccount();
        await CreateAsync(Tx(account, 100));

        var result = await ListAsync(new TransactionListQuery { Search = "%" });

        result.Items.Should().NotContain(i => i.AccountId == account);
    }

    [Fact]
    public async Task ListAsync_ReadsDoNotTrackEntities()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await scope.ServiceProvider.GetRequiredService<ITransactionService>().ListAsync(new TransactionListQuery(), CancellationToken.None);

        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    // ---- detail ----
    [Fact]
    public async Task GetAsync_ReturnsFlagsWithReasonsAndInvestigation()
    {
        var created = await CreateAsync(Tx(amountMinor: 2_000_000));

        var detail = await WithServiceAsync(s => s.GetAsync(created!.TransactionId, CancellationToken.None));

        detail.Should().NotBeNull();
        detail!.Flags.Should().ContainSingle().Which.RuleName.Should().Be("Large amount");
        detail.Investigation!.Status.Should().Be(InvestigationStatus.New);
        detail.RiskLevel.Should().Be(RiskLevel.Medium);
        detail.Category.Should().Be("Groceries");
    }

    [Fact]
    public async Task GetAsync_Unknown_ReturnsNull()
    {
        (await WithServiceAsync(s => s.GetAsync(999_999, CancellationToken.None))).Should().BeNull();
    }
}
