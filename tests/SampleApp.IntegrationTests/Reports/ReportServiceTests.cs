using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Core.Reports;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Reports;

/// <summary>
/// Each test works in its own calendar year, far in the past, so tests never see each other's rows
/// and every expected figure below can be checked by hand.
/// </summary>
public sealed class ReportServiceTests : IClassFixture<AuthAppFactory>
{
    private readonly AuthAppFactory _factory;
    private static int s_counter = 3000;

    private readonly ReportData _data;
    private readonly int _year = Interlocked.Increment(ref s_counter);

    public ReportServiceTests(AuthAppFactory factory)
    {
        _factory = factory;
        _data = new ReportData(factory);
    }

    private async Task<T> WithServiceAsync<T>(Func<IReportService, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IReportService>());
    }

    private static DateTime At(int year, int month, int day, int hour = 12, int minute = 0, int second = 0) => new(year, month, day, hour, minute, second, DateTimeKind.Utc);

    private static (RiskLevel, int, InvestigationStatus) Inv(RiskLevel level, int score, InvestigationStatus status) => (level, score, status);

    /// <summary>The known data set for 03-01 to 03-10 of the test's own year (inclusive). See the expected figures in the tests.</summary>
    private async Task SeedKnownSetAsync()
    {
        await _data.AddAsync("ACC-A", At(_year, 3, 1), ["LARGE_AMOUNT", "STRUCTURING"], Inv(RiskLevel.High, 70, InvestigationStatus.New));
        await _data.AddAsync("ACC-A", At(_year, 3, 1, 15), ["LARGE_AMOUNT"], Inv(RiskLevel.Medium, 40, InvestigationStatus.InReview));
        await _data.AddAsync("ACC-B", At(_year, 3, 2), ["REPEATED_TXN"], Inv(RiskLevel.Medium, 35, InvestigationStatus.InReview));
        await _data.AddAsync("ACC-C", At(_year, 3, 5));
        await _data.AddAsync("ACC-C", At(_year, 3, 5, 18));
        await _data.AddAsync("ACC-A", At(_year, 3, 10, 23, 59, 59), ["UNUSUAL_LOCATION"], Inv(RiskLevel.Low, 20, InvestigationStatus.Escalated));

        // A transaction a re-run found clean keeps its investigation at score 0, but it is not flagged.
        await _data.AddAsync("ACC-D", At(_year, 3, 3), null, Inv(RiskLevel.Low, 0, InvestigationStatus.New));

        // Outside the range by one second on either side: must never be counted.
        await _data.AddAsync("ACC-A", At(_year, 2, 28, 23, 59, 59), ["LARGE_AMOUNT"], Inv(RiskLevel.High, 90, InvestigationStatus.ConfirmedFraud));
        await _data.AddAsync("ACC-A", At(_year, 3, 11, 0, 0, 0), ["LARGE_AMOUNT"], Inv(RiskLevel.High, 90, InvestigationStatus.ConfirmedFraud));
    }

    private DateOnly KnownFrom => new(_year, 3, 1);
    private DateOnly KnownTo => new(_year, 3, 10);

    // ---- dashboard (AC-D1, AC-D2) ----
    [Fact]
    public async Task Dashboard_KnownDataSet_TotalsAndPercentMatch()
    {
        await SeedKnownSetAsync();

        var data = await WithServiceAsync(s => s.GetDashboardAsync(KnownFrom, KnownTo, CancellationToken.None));

        (data.From, data.To).Should().Be((KnownFrom, KnownTo));
        data.TotalTransactions.Should().Be(7);
        data.FlaggedTransactions.Should().Be(4);
        data.FlaggedPercent.Should().Be(57.1m);
    }

    [Fact]
    public async Task Dashboard_KnownDataSet_RiskAndStatusCountsMatchAndSumToFlagged()
    {
        await SeedKnownSetAsync();

        var data = await WithServiceAsync(s => s.GetDashboardAsync(KnownFrom, KnownTo, CancellationToken.None));

        data.ByRisk.Should().BeEquivalentTo(new Dictionary<RiskLevel, int> { [RiskLevel.Low] = 1, [RiskLevel.Medium] = 2, [RiskLevel.High] = 1 });
        data.ByStatus.Should().BeEquivalentTo(new Dictionary<InvestigationStatus, int>
        {
            [InvestigationStatus.New] = 1,
            [InvestigationStatus.InReview] = 2,
            [InvestigationStatus.Escalated] = 1,
            [InvestigationStatus.ConfirmedFraud] = 0,
            [InvestigationStatus.FalsePositive] = 0,
            [InvestigationStatus.Closed] = 0,
        });
        data.ByRisk.Values.Sum().Should().Be(data.FlaggedTransactions);
        data.ByStatus.Values.Sum().Should().Be(data.FlaggedTransactions);
    }

    [Fact]
    public async Task Dashboard_KnownDataSet_DailyTrendIsZeroFilledAndExact()
    {
        await SeedKnownSetAsync();

        var data = await WithServiceAsync(s => s.GetDashboardAsync(KnownFrom, KnownTo, CancellationToken.None));

        data.Granularity.Should().Be(TrendGranularity.Day);
        data.Trend.Should().HaveCount(10);
        data.Trend.Select(p => p.Start).Should().Equal(Enumerable.Range(0, 10).Select(i => KnownFrom.AddDays(i)));
        data.Trend.Select(p => (p.Total, p.Flagged)).Should().Equal(
            (2, 2), // 03-01
            (1, 1), // 03-02
            (1, 0), // 03-03 (clean after re-run)
            (0, 0), // 03-04
            (2, 0), // 03-05
            (0, 0),
            (0, 0),
            (0, 0),
            (0, 0),
            (1, 1)); // 03-10, 23:59:59 is still inside the last day
        data.Trend.Sum(p => p.Total).Should().Be(data.TotalTransactions);
        data.Trend.Sum(p => p.Flagged).Should().Be(data.FlaggedTransactions);
    }

    [Fact]
    public async Task Dashboard_KnownDataSet_TopRulesAndAccountsAreRankedWithStableTies()
    {
        await SeedKnownSetAsync();

        var data = await WithServiceAsync(s => s.GetDashboardAsync(KnownFrom, KnownTo, CancellationToken.None));

        data.TopRules.Select(r => (r.Code, r.Count)).Should().Equal(("LARGE_AMOUNT", 2), ("REPEATED_TXN", 1), ("STRUCTURING", 1), ("UNUSUAL_LOCATION", 1));
        data.TopRules[0].Name.Should().NotBeNullOrWhiteSpace();
        data.TopAccounts.Select(a => (a.AccountId, a.FlaggedCount)).Should().Equal(("ACC-A", 3), ("ACC-B", 1));
    }

    [Fact]
    public async Task Dashboard_EmptyRange_IsAllZerosWithoutDividingByZero()
    {
        var from = new DateOnly(2010, 1, 1);
        var to = new DateOnly(2010, 1, 5);

        var data = await WithServiceAsync(s => s.GetDashboardAsync(from, to, CancellationToken.None));

        (data.TotalTransactions, data.FlaggedTransactions, data.FlaggedPercent).Should().Be((0, 0, 0m));
        data.ByRisk.Values.Should().OnlyContain(v => v == 0);
        data.ByRisk.Keys.Should().BeEquivalentTo([RiskLevel.Low, RiskLevel.Medium, RiskLevel.High]);
        data.ByStatus.Should().HaveCount(6).And.ContainValues(0);
        data.Trend.Should().HaveCount(5).And.OnlyContain(p => p.Total == 0 && p.Flagged == 0);
        data.TopRules.Should().BeEmpty();
        data.TopAccounts.Should().BeEmpty();
    }

    [Fact]
    public async Task Dashboard_TopLists_AreLimitedToFive()
    {
        for (var i = 1; i <= 7; i++)
        {
            await _data.AddAsync($"ACC-TOP{i}", At(2011, 5, i), ["LARGE_AMOUNT"], Inv(RiskLevel.Medium, 40, InvestigationStatus.New));
        }

        var data = await WithServiceAsync(s => s.GetDashboardAsync(new DateOnly(2011, 5, 1), new DateOnly(2011, 5, 31), CancellationToken.None));

        data.TopAccounts.Should().HaveCount(5);
        data.TopAccounts.Select(a => a.AccountId).Should().Equal("ACC-TOP1", "ACC-TOP2", "ACC-TOP3", "ACC-TOP4", "ACC-TOP5");
    }

    [Fact]
    public async Task Dashboard_LongRange_UsesWeeksStartingMonday()
    {
        // 2002-01-01 is a Tuesday; its week starts Monday 2001-12-31.
        await _data.AddAsync("ACC-W", At(2002, 1, 1), ["LARGE_AMOUNT"], Inv(RiskLevel.High, 70, InvestigationStatus.New));
        await _data.AddAsync("ACC-W", At(2002, 1, 6)); // Sunday, same week
        await _data.AddAsync("ACC-W", At(2002, 1, 7), ["LARGE_AMOUNT"], Inv(RiskLevel.High, 70, InvestigationStatus.New)); // next Monday

        var data = await WithServiceAsync(s => s.GetDashboardAsync(new DateOnly(2002, 1, 1), new DateOnly(2002, 3, 1), CancellationToken.None));

        data.Granularity.Should().Be(TrendGranularity.Week);
        data.Trend.Should().HaveCount(9);
        data.Trend.Should().OnlyContain(p => p.Start.DayOfWeek == DayOfWeek.Monday);
        data.Trend[0].Should().Be(new TrendPoint(new DateOnly(2001, 12, 31), 2, 1));
        data.Trend[1].Should().Be(new TrendPoint(new DateOnly(2002, 1, 7), 1, 1));
        data.Trend.Sum(p => p.Total).Should().Be(data.TotalTransactions).And.Be(3);
    }

    [Fact]
    public async Task Dashboard_31DayRange_IsStillDaily_32IsWeekly()
    {
        var thirtyOne = await WithServiceAsync(s => s.GetDashboardAsync(new DateOnly(2012, 1, 1), new DateOnly(2012, 1, 31), CancellationToken.None));
        var thirtyTwo = await WithServiceAsync(s => s.GetDashboardAsync(new DateOnly(2012, 1, 1), new DateOnly(2012, 2, 1), CancellationToken.None));

        thirtyOne.Granularity.Should().Be(TrendGranularity.Day);
        thirtyOne.Trend.Should().HaveCount(31);
        thirtyTwo.Granularity.Should().Be(TrendGranularity.Week);
    }

    [Fact]
    public async Task DefaultRangeDays_ReadsTheSetting_AndFallsBackTo30WhenInvalid()
    {
        var original = await WithServiceAsync(s => s.GetDefaultRangeDaysAsync(CancellationToken.None));
        try
        {
            await _data.SetSettingAsync(SettingKeys.DashboardDefaultRangeDays, "7");
            (await WithServiceAsync(s => s.GetDefaultRangeDaysAsync(CancellationToken.None))).Should().Be(7);

            await _data.SetSettingAsync(SettingKeys.DashboardDefaultRangeDays, "abc");
            (await WithServiceAsync(s => s.GetDefaultRangeDaysAsync(CancellationToken.None))).Should().Be(30);

            await _data.SetSettingAsync(SettingKeys.DashboardDefaultRangeDays, "0");
            (await WithServiceAsync(s => s.GetDefaultRangeDaysAsync(CancellationToken.None))).Should().Be(30);
        }
        finally
        {
            await _data.SetSettingAsync(SettingKeys.DashboardDefaultRangeDays, original.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    // ---- suspicious report (AC-D3) ----
    private static SuspiciousQuery Q(DateOnly? from = null, DateOnly? to = null, RiskLevel? risk = null, InvestigationStatus? status = null) => new(from, to, risk, status);

    private async Task<IReadOnlyList<SuspiciousRow>> ReportAsync(SuspiciousQuery query) =>
        (await WithServiceAsync(s => s.GetSuspiciousAsync(query, 1, 100, CancellationToken.None))).Items;

    [Fact]
    public async Task Suspicious_DateFilter_ReturnsOnlyFlaggedRowsInRange_OrderedByScoreThenNewest()
    {
        await SeedKnownSetAsync();

        var rows = await ReportAsync(Q(KnownFrom, KnownTo));

        rows.Select(r => r.RiskScore).Should().Equal(70, 40, 35, 20);
        rows.Select(r => r.AccountId).Should().Equal("ACC-A", "ACC-A", "ACC-B", "ACC-A");
        var lower = At(_year, 3, 1, 0);
        var upper = At(_year, 3, 11, 0);
        rows.Should().OnlyContain(r => r.TransactionUtc >= lower && r.TransactionUtc < upper);
    }

    [Fact]
    public async Task Suspicious_SameScore_IsOrderedNewestFirst()
    {
        await _data.AddAsync("ACC-S1", At(2013, 1, 1), ["LARGE_AMOUNT"], Inv(RiskLevel.Medium, 50, InvestigationStatus.New));
        await _data.AddAsync("ACC-S2", At(2013, 1, 3), ["LARGE_AMOUNT"], Inv(RiskLevel.Medium, 50, InvestigationStatus.New));
        await _data.AddAsync("ACC-S3", At(2013, 1, 2), ["LARGE_AMOUNT"], Inv(RiskLevel.Medium, 50, InvestigationStatus.New));

        var rows = await ReportAsync(Q(new DateOnly(2013, 1, 1), new DateOnly(2013, 1, 31)));

        rows.Select(r => r.AccountId).Should().Equal("ACC-S2", "ACC-S3", "ACC-S1");
    }

    [Fact]
    public async Task Suspicious_RiskFilter_MatchesOnlyThatLevel()
    {
        await SeedKnownSetAsync();

        var rows = await ReportAsync(Q(KnownFrom, KnownTo, risk: RiskLevel.Medium));

        rows.Select(r => r.RiskScore).Should().Equal(40, 35);
        rows.Should().OnlyContain(r => r.RiskLevel == RiskLevel.Medium);
    }

    [Fact]
    public async Task Suspicious_StatusFilter_MatchesOnlyThatStatus()
    {
        await SeedKnownSetAsync();

        var rows = await ReportAsync(Q(KnownFrom, KnownTo, status: InvestigationStatus.Escalated));

        rows.Should().ContainSingle().Which.RiskScore.Should().Be(20);
    }

    [Fact]
    public async Task Suspicious_AllFiltersTogether_AreCombinedWithAnd()
    {
        await SeedKnownSetAsync();

        var hit = await ReportAsync(Q(KnownFrom, new DateOnly(_year, 3, 1), RiskLevel.Medium, InvestigationStatus.InReview));
        var miss = await ReportAsync(Q(KnownFrom, KnownTo, RiskLevel.High, InvestigationStatus.InReview));

        hit.Should().ContainSingle().Which.RiskScore.Should().Be(40);
        miss.Should().BeEmpty();
    }

    [Fact]
    public async Task Suspicious_OpenEndedDates_OnlyFromOrOnlyTo()
    {
        await SeedKnownSetAsync();

        var fromOnly = await ReportAsync(Q(from: new DateOnly(_year, 3, 10)));
        var toOnly = await ReportAsync(Q(to: new DateOnly(_year, 3, 1)));

        fromOnly.Select(r => r.TransactionUtc.Date).Should().Contain(new DateTime(_year, 3, 10)).And.OnlyContain(d => d >= new DateTime(_year, 3, 10));
        var limit = At(_year, 3, 2, 0);
        toOnly.Should().OnlyContain(r => r.TransactionUtc < limit);
        toOnly.Select(r => r.RiskScore).Should().Contain([90, 70, 40]);
    }

    [Fact]
    public async Task Suspicious_ExcludesCleanTransactionsAndOnesWithoutFlags()
    {
        await SeedKnownSetAsync();

        var rows = await ReportAsync(Q(KnownFrom, KnownTo));

        rows.Select(r => r.AccountId).Should().NotContain(["ACC-C", "ACC-D"]);
    }

    [Fact]
    public async Task Suspicious_RowShowsTransactionDetailsAndRulesJoinedInCodeOrder()
    {
        await _data.AddAsync("ACC-ROW", At(2014, 7, 4, 9, 30), ["STRUCTURING", "LARGE_AMOUNT"], Inv(RiskLevel.High, 70, InvestigationStatus.Escalated), counterparty: "Acme Ltd", amountMinor: 250_000, location: "GB-LON");

        var row = (await ReportAsync(Q(new DateOnly(2014, 7, 1), new DateOnly(2014, 7, 31)))).Single();

        row.Should().BeEquivalentTo(new
        {
            AccountId = "ACC-ROW",
            Counterparty = "Acme Ltd",
            AmountMinor = 250_000L,
            Currency = "USD",
            Location = "GB-LON",
            Channel = "Online",
            RiskScore = 70,
            RiskLevel = RiskLevel.High,
            Status = InvestigationStatus.Escalated,
            Rules = "LARGE_AMOUNT, STRUCTURING",
        });
        row.Category.Should().NotBeNullOrWhiteSpace();
        row.TransactionUtc.Should().Be(At(2014, 7, 4, 9, 30));
    }

    [Fact]
    public async Task Suspicious_Paging_SplitsRowsAndReportsTotal()
    {
        for (var i = 1; i <= 5; i++)
        {
            await _data.AddAsync($"ACC-P{i}", At(2015, 2, i), ["LARGE_AMOUNT"], Inv(RiskLevel.Medium, 40 + i, InvestigationStatus.New));
        }

        var query = Q(new DateOnly(2015, 2, 1), new DateOnly(2015, 2, 28));
        var page1 = await WithServiceAsync(s => s.GetSuspiciousAsync(query, 1, 2, CancellationToken.None));
        var page3 = await WithServiceAsync(s => s.GetSuspiciousAsync(query, 3, 2, CancellationToken.None));
        var beyond = await WithServiceAsync(s => s.GetSuspiciousAsync(query, 99, 2, CancellationToken.None));

        (page1.TotalCount, page1.TotalPages).Should().Be((5, 3));
        page1.Items.Select(r => r.RiskScore).Should().Equal(45, 44);
        page3.Items.Select(r => r.RiskScore).Should().Equal(41);
        beyond.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Export_UsesTheSameFiltersAndOrderAsTheScreen_WithoutPaging()
    {
        await SeedKnownSetAsync();
        var query = Q(KnownFrom, KnownTo, risk: RiskLevel.Medium);

        var screen = await ReportAsync(query);
        var export = await WithServiceAsync(s => s.ExportSuspiciousAsync(query, CancellationToken.None));

        export.Truncated.Should().BeFalse();
        export.Rows.Should().Equal(screen);
    }

    [Fact]
    public async Task Export_ReturnsAllMatchingRowsEvenWhenMoreThanOneScreenPage()
    {
        for (var i = 1; i <= 25; i++)
        {
            await _data.AddAsync($"ACC-X{i}", At(2016, 4, 1, 0, i), ["LARGE_AMOUNT"], Inv(RiskLevel.Low, 10, InvestigationStatus.New));
        }

        var export = await WithServiceAsync(s => s.ExportSuspiciousAsync(Q(new DateOnly(2016, 4, 1), new DateOnly(2016, 4, 30)), CancellationToken.None));

        export.Rows.Should().HaveCount(25);
    }
}
