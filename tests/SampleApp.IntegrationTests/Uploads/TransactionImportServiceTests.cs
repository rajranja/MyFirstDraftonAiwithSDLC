using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Core.Uploads;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Uploads;

public sealed class TransactionImportServiceTests : IClassFixture<AuthAppFactory>, IAsyncLifetime
{
    private const string Header = "AccountId,TransactionDate,Amount,Currency,Category,Location,Channel,ExternalRef,Counterparty";

    private readonly AuthAppFactory _factory;
    private int _analystId;

    public TransactionImportServiceTests(AuthAppFactory factory) => _factory = factory;

    public async Task InitializeAsync() =>
        _analystId = await WithDbAsync(db => db.Users.Where(u => u.UserName == "analyst").Select(u => u.Id).SingleAsync());

    public Task DisposeAsync() => Task.CompletedTask;

    private static string NewAccount() => $"ACC-{Guid.NewGuid():N}"[..16];

    private static string Day(int daysAgo = 3) => DateTime.UtcNow.AddDays(-daysAgo).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    private static string Row(string account, string amount = "50.00", string? externalRef = null, string category = "Groceries",
        string? when = null, string location = "US-NYC", string counterparty = "Shop") =>
        $"{account},{when ?? Day()},{amount},USD,{category},{location},Online,{externalRef},{counterparty}";

    private static string Csv(params string[] rows) => Header + "\n" + string.Join("\n", rows) + "\n";

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<ImportOutcome> ImportAsync(string csv, string fileName = "batch.csv")
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITransactionImportService>()
            .ImportCsvAsync(fileName, csv, _analystId, CancellationToken.None);
    }

    // ---- AC-U1 ----
    [Fact]
    public async Task ImportCsvAsync_ValidFile_SavesAllRowsInOneBatchWithASummary()
    {
        var account = NewAccount();
        var csv = Csv(Row(account, "10.00"), Row(account, "20.00"), Row(account, "30.00"));

        var outcome = await ImportAsync(csv, "march.csv");

        outcome.IsRejected.Should().BeFalse();
        outcome.RowsTotal.Should().Be(3);
        outcome.RowsAccepted.Should().Be(3);
        outcome.RowsRejected.Should().Be(0);
        outcome.RowsFlagged.Should().Be(0);
        var batch = await WithDbAsync(db => db.UploadBatches.SingleAsync(b => b.Id == outcome.BatchId));
        batch.FileName.Should().Be("march.csv");
        batch.UploadedByUserId.Should().Be(_analystId);
        (batch.RowsTotal, batch.RowsAccepted, batch.RowsRejected).Should().Be((3, 3, 0));
        var saved = await WithDbAsync(db => db.Transactions.Where(t => t.AccountId == account).ToListAsync());
        saved.Should().HaveCount(3);
        saved.Should().OnlyContain(t => t.Source == TransactionSource.Upload && t.UploadBatchId == batch.Id && t.CreatedByUserId == _analystId);
        saved.Select(t => t.AmountMinor).Should().BeEquivalentTo(new long[] { 1_000, 2_000, 3_000 });
    }

    [Fact]
    public async Task ImportCsvAsync_RowsAreAnalysedAndFlaggedRowsOpenInvestigations()
    {
        var account = NewAccount();
        var csv = Csv(Row(account, "20000.00", "REF-" + Guid.NewGuid().ToString("N")[..8]), Row(account, "5.00"));

        var outcome = await ImportAsync(csv);

        outcome.RowsFlagged.Should().Be(1);
        var large = await WithDbAsync(db => db.Transactions.Include(t => t.Flags).Include(t => t.Investigation)
            .SingleAsync(t => t.AccountId == account && t.AmountMinor == 2_000_000));
        large.Flags.Should().ContainSingle();
        large.Investigation!.Status.Should().Be(InvestigationStatus.New);
        var small = await WithDbAsync(db => db.Transactions.Include(t => t.Investigation).SingleAsync(t => t.AccountId == account && t.AmountMinor == 500));
        small.Investigation.Should().BeNull();
    }

    [Fact]
    public async Task ImportCsvAsync_LaterRowsSeeEarlierRowsOfTheSameFileAsHistory()
    {
        var account = NewAccount();
        var t = DateTime.UtcNow.AddHours(-2);
        string At(int minutes) => t.AddMinutes(minutes).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
        var csv = Csv(
            Row(account, "77.00", when: At(0)),
            Row(account, "77.00", when: At(2)),
            Row(account, "77.00", when: At(4)));

        var outcome = await ImportAsync(csv);

        outcome.RowsFlagged.Should().Be(1); // the third identical transaction in 10 minutes
        (await WithDbAsync(db => db.Flags.CountAsync(f => f.Transaction!.AccountId == account))).Should().Be(1);
    }

    [Fact]
    public async Task ImportCsvAsync_AllCleanOrAllBad_StillRecordsTheBatchCounts()
    {
        var outcome = await ImportAsync(Csv(Row(NewAccount(), "-1"), Row(NewAccount(), "abc")));

        outcome.IsRejected.Should().BeFalse();
        (outcome.RowsTotal, outcome.RowsAccepted, outcome.RowsRejected).Should().Be((2, 0, 2));
        var batch = await WithDbAsync(db => db.UploadBatches.SingleAsync(b => b.Id == outcome.BatchId));
        (batch.RowsAccepted, batch.RowsRejected).Should().Be((0, 2));
    }

    // ---- AC-U2 ----
    [Fact]
    public async Task ImportCsvAsync_BadRowsAreRejectedWithRowNumbersAndTheGoodRowsStillImport()
    {
        var account = NewAccount();
        var csv = Csv(Row(account, "10.00"), Row(account, "0"), Row(account, "30.00", category: "Nope"), Row(account, "40.00"));

        var outcome = await ImportAsync(csv);

        outcome.RowsTotal.Should().Be(4);
        outcome.RowsAccepted.Should().Be(2);
        outcome.RowErrors.Select(e => e.RowNumber).Should().Equal(3, 4);
        outcome.RowErrors[0].Message.Should().Contain("greater than zero");
        outcome.RowErrors[1].Message.Should().Contain("Nope");
        (await WithDbAsync(db => db.Transactions.CountAsync(x => x.AccountId == account))).Should().Be(2);
    }

    [Fact]
    public async Task ImportCsvAsync_InactiveCategory_RejectsThatRow()
    {
        var name = $"Closed-{Guid.NewGuid():N}"[..16];
        await WithDbAsync(async db =>
        {
            db.Categories.Add(new TransactionCategory { Name = name, IsActive = false });
            await db.SaveChangesAsync();
            return 0;
        });

        var outcome = await ImportAsync(Csv(Row(NewAccount(), category: name)));

        outcome.RowErrors.Should().ContainSingle().Which.Message.Should().Contain("inactive");
    }

    [Fact]
    public async Task ImportCsvAsync_ExternalRefAlreadyImported_RejectsTheRowAndKeepsTheOriginal()
    {
        var reference = "REF-" + Guid.NewGuid().ToString("N")[..10];
        var first = await ImportAsync(Csv(Row(NewAccount(), "11.00", reference)));
        var secondAccount = NewAccount();

        var second = await ImportAsync(Csv(Row(secondAccount, "22.00", reference), Row(secondAccount, "33.00")));

        first.RowsAccepted.Should().Be(1);
        second.RowsAccepted.Should().Be(1);
        second.RowErrors.Should().ContainSingle().Which.Message.Should().Contain("already imported");
        (await WithDbAsync(db => db.Transactions.CountAsync(t => t.ExternalRef == reference))).Should().Be(1);
    }

    [Fact]
    public async Task ImportCsvAsync_StructuralError_SavesNothingAndNoBatch()
    {
        var account = NewAccount();
        var batchesBefore = await WithDbAsync(db => db.UploadBatches.CountAsync());

        var outcome = await ImportAsync("AccountId,Amount\n" + account + ",5\n");

        outcome.IsRejected.Should().BeTrue();
        outcome.StructuralError.Should().Contain("missing required column");
        outcome.BatchId.Should().BeNull();
        (await WithDbAsync(db => db.UploadBatches.CountAsync())).Should().Be(batchesBefore);
        (await WithDbAsync(db => db.Transactions.CountAsync(t => t.AccountId == account))).Should().Be(0);
    }

    [Fact]
    public async Task ImportCsvAsync_MoreRowsThanTheConfiguredLimit_IsRejectedWholesale()
    {
        await SetSettingAsync(SettingKeys.UploadMaxRows, "2");
        try
        {
            var account = NewAccount();

            var outcome = await ImportAsync(Csv(Row(account), Row(account, "2"), Row(account, "3")));

            outcome.StructuralError.Should().Contain("more than 2 rows");
            (await WithDbAsync(db => db.Transactions.CountAsync(t => t.AccountId == account))).Should().Be(0);
        }
        finally
        {
            await SetSettingAsync(SettingKeys.UploadMaxRows, "5000");
        }
    }

    // ---- limits ----
    [Fact]
    public async Task GetLimitsAsync_ReadsTheSettings()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var limits = await scope.ServiceProvider.GetRequiredService<ITransactionImportService>().GetLimitsAsync(CancellationToken.None);

        limits.MaxFileBytes.Should().Be(5L * 1024 * 1024);
        limits.MaxRows.Should().Be(5000);
    }

    [Fact]
    public async Task GetLimitsAsync_InvalidSetting_FallsBackToTheDefault()
    {
        await SetSettingAsync(SettingKeys.UploadMaxFileSizeMb, "not-a-number");
        try
        {
            await using var scope = _factory.Services.CreateAsyncScope();

            var limits = await scope.ServiceProvider.GetRequiredService<ITransactionImportService>().GetLimitsAsync(CancellationToken.None);

            limits.MaxFileBytes.Should().Be(5L * 1024 * 1024);
        }
        finally
        {
            await SetSettingAsync(SettingKeys.UploadMaxFileSizeMb, "5");
        }
    }

    private Task SetSettingAsync(string key, string value) =>
        WithDbAsync(async db =>
        {
            var setting = await db.Settings.SingleAsync(s => s.Key == key);
            setting.Value = value;
            await db.SaveChangesAsync();
            return 0;
        });
}
