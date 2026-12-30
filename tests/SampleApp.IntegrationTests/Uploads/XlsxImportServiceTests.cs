using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Core.Uploads;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;
using SampleApp.UnitTests.Uploads;

namespace SampleApp.IntegrationTests.Uploads;

public sealed class XlsxImportServiceTests : IClassFixture<AuthAppFactory>, IAsyncLifetime
{
    private static readonly object?[] HeaderCells =
        { "AccountId", "TransactionDate", "Amount", "Currency", "Category", "Location", "Channel", "ExternalRef", "Counterparty" };

    private readonly AuthAppFactory _factory;
    private int _analystId;

    public XlsxImportServiceTests(AuthAppFactory factory) => _factory = factory;

    public async Task InitializeAsync() =>
        _analystId = await WithDbAsync(db => db.Users.Where(u => u.UserName == "analyst").Select(u => u.Id).SingleAsync());

    public Task DisposeAsync() => Task.CompletedTask;

    private static string NewAccount() => $"ACC-{Guid.NewGuid():N}"[..16];

    private static DateTime Day(int daysAgo = 3) => DateTime.UtcNow.Date.AddDays(-daysAgo).AddHours(10);

    private static object?[] Row(string account, object amount, string category = "Groceries", object? when = null, string? externalRef = null) =>
        new object?[] { account, when ?? Day(), amount, "USD", category, "US-NYC", "Online", externalRef, "Shop" };

    private static XlsxBuilder Book(params object?[][] rows)
    {
        var book = new XlsxBuilder().Row(HeaderCells);
        foreach (var row in rows)
        {
            book.Row(row);
        }

        return book;
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<ImportOutcome> ImportAsync(byte[] data, string fileName = "batch.xlsx")
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITransactionImportService>()
            .ImportXlsxAsync(fileName, data, _analystId, CancellationToken.None);
    }

    [Fact]
    public async Task ImportXlsxAsync_ValidWorkbook_SavesRowsInOneBatchWithExactAmounts()
    {
        var account = NewAccount();
        var data = Book(Row(account, 10.10m), Row(account, 20), Row(account, 0.1m + 0.2m)).Build();

        var outcome = await ImportAsync(data, "march.xlsx");

        outcome.IsRejected.Should().BeFalse();
        (outcome.RowsTotal, outcome.RowsAccepted, outcome.RowsRejected).Should().Be((3, 3, 0));
        var batch = await WithDbAsync(db => db.UploadBatches.SingleAsync(b => b.Id == outcome.BatchId));
        batch.FileName.Should().Be("march.xlsx");
        var saved = await WithDbAsync(db => db.Transactions.Where(t => t.AccountId == account).ToListAsync());
        saved.Should().OnlyContain(t => t.Source == TransactionSource.Upload && t.UploadBatchId == batch.Id);
        saved.Select(t => t.AmountMinor).Should().BeEquivalentTo(new long[] { 1_010, 2_000, 30 });
    }

    [Fact]
    public async Task ImportXlsxAsync_RealExcelDatesAndIsoTextDates_AreBothAccepted()
    {
        var account = NewAccount();
        var iso = Day(5).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
        var data = Book(Row(account, 10, when: Day(4)), Row(account, 11, when: iso)).Build();

        var outcome = await ImportAsync(data);

        (outcome.RowsAccepted, outcome.RowsRejected).Should().Be((2, 0));
    }

    [Fact]
    public async Task ImportXlsxAsync_BadRowsAreReportedWithTheSheetRowNumber()
    {
        var account = NewAccount();
        var data = new XlsxBuilder()
            .Row(HeaderCells)
            .Row(Row(account, 10))
            .RowAt(5, Row(account, 0))
            .RowAt(7, Row(account, 30, category: "Nope"))
            .Build();

        var outcome = await ImportAsync(data);

        outcome.RowsAccepted.Should().Be(1);
        outcome.RowErrors.Select(e => e.RowNumber).Should().Equal(5, 7);
        (await WithDbAsync(db => db.Transactions.CountAsync(t => t.AccountId == account))).Should().Be(1);
    }

    [Fact]
    public async Task ImportXlsxAsync_MissingColumn_RejectsTheWholeFileAndSavesNothing()
    {
        var before = await WithDbAsync(db => db.UploadBatches.CountAsync());
        var data = new XlsxBuilder().Row("AccountId", "Amount").Row("A1", 5).Build();

        var outcome = await ImportAsync(data);

        outcome.IsRejected.Should().BeTrue();
        (await WithDbAsync(db => db.UploadBatches.CountAsync())).Should().Be(before);
    }

    [Fact]
    public async Task ImportXlsxAsync_NotAWorkbook_IsRejectedWithAPlainMessage()
    {
        var outcome = await ImportAsync(new byte[] { 1, 2, 3, 4 });

        outcome.IsRejected.Should().BeTrue();
        outcome.StructuralError.Should().Be("The file is not a valid Excel (.xlsx) workbook.");
    }

    [Fact]
    public async Task ImportXlsxAsync_MoreRowsThanTheLimit_IsRejected()
    {
        var limits = await _factory.Services.CreateAsyncScope().ServiceProvider
            .GetRequiredService<ITransactionImportService>().GetLimitsAsync(CancellationToken.None);
        var account = NewAccount();
        var book = Book();
        for (var i = 0; i <= limits.MaxRows; i++)
        {
            book.Row(Row(account, 1 + i));
        }

        var outcome = await ImportAsync(book.Build());

        outcome.IsRejected.Should().BeTrue();
        (await WithDbAsync(db => db.Transactions.CountAsync(t => t.AccountId == account))).Should().Be(0);
    }

    [Fact]
    public async Task ImportXlsxAsync_ExternalRefAlreadyImported_RejectsOnlyThatRow()
    {
        var account = NewAccount();
        var reference = "REF-" + Guid.NewGuid().ToString("N")[..10];
        await ImportAsync(Book(Row(account, 10, externalRef: reference)).Build());

        var outcome = await ImportAsync(Book(Row(account, 11, externalRef: reference), Row(account, 12)).Build());

        (outcome.RowsAccepted, outcome.RowsRejected).Should().Be((1, 1));
        outcome.RowErrors.Single().Message.Should().Contain("already imported");
    }

    [Fact]
    public async Task ImportXlsxAsync_WorkbookSavedByExcel_ImportsWithExactAmountsAndDates()
    {
        var data = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Uploads", "Fixtures", "excel-authored.xlsx"));

        var outcome = await ImportAsync(data, "excel-authored.xlsx");

        outcome.IsRejected.Should().BeFalse(outcome.StructuralError);
        outcome.RowErrors.Should().BeEmpty();
        (outcome.RowsTotal, outcome.RowsAccepted, outcome.RowsRejected).Should().Be((3, 3, 0));
        var saved = await WithDbAsync(db => db.Transactions.Where(t => t.UploadBatchId == outcome.BatchId).OrderBy(t => t.TransactionUtc).ToListAsync());
        saved.Select(t => t.AmountMinor).Should().Equal(12_550L, 10L, 123_456_789L);
        saved[0].TransactionUtc.Should().Be(new DateTime(2026, 5, 1, 10, 30, 0, DateTimeKind.Utc));
        saved[0].ExternalRef.Should().Be("XL-REF-1");
    }
}
