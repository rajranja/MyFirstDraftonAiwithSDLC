using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SampleApp.Core.Domain;

namespace SampleApp.IntegrationTests.Data;

public sealed class SchemaTests
{
    // ---- uniqueness (case-insensitive for names/codes) ----
    [Theory]
    [InlineData("admin", "admin")]
    [InlineData("admin", "ADMIN")]
    public async Task Users_DuplicateUserName_IsRejected(string first, string second)
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        context.Users.Add(SqliteTestDb.NewUser(first));
        await context.SaveChangesAsync();

        context.Users.Add(SqliteTestDb.NewUser(second));
        var act = () => context.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Categories_DuplicateName_IsRejectedIgnoringCase()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        context.Categories.Add(SqliteTestDb.NewCategory("Travel"));
        await context.SaveChangesAsync();

        context.Categories.Add(SqliteTestDb.NewCategory("TRAVEL"));
        var act = () => context.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task FraudRules_DuplicateCode_IsRejectedIgnoringCase()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        context.FraudRules.Add(SqliteTestDb.NewRule("LARGE"));
        await context.SaveChangesAsync();

        context.FraudRules.Add(SqliteTestDb.NewRule("large"));
        var act = () => context.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task SystemSettings_DuplicateKey_IsRejected()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        context.Settings.Add(new SystemSetting { Key = "Risk.HighThreshold", Value = "60", Description = "d" });
        await context.SaveChangesAsync();

        await using var second = db.CreateContext();
        second.Settings.Add(new SystemSetting { Key = "Risk.HighThreshold", Value = "70", Description = "d" });
        var act = () => second.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Investigations_SecondInvestigationForSameTransaction_IsRejected()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        var transaction = SqliteTestDb.NewTransaction(SqliteTestDb.NewCategory(), SqliteTestDb.NewUser());
        transaction.Investigation = new Investigation { RiskScore = 40, RiskLevel = RiskLevel.Medium, Status = InvestigationStatus.New, UpdatedUtc = DateTime.UtcNow };
        context.Transactions.Add(transaction);
        await context.SaveChangesAsync();

        await using var second = db.CreateContext();
        second.Investigations.Add(new Investigation { TransactionId = transaction.Id, RiskScore = 10, RiskLevel = RiskLevel.Low, Status = InvestigationStatus.New, UpdatedUtc = DateTime.UtcNow });
        var act = () => second.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    // ---- SQLite storage rules: money as long minor units, timestamps as UTC ----
    [Fact]
    public async Task Transactions_AmountMinor_RoundTripsLargeValuesExactly()
    {
        using var db = new SqliteTestDb();
        var amount = 9_999_999_999_99L;
        int id;
        await using (var context = db.CreateContext())
        {
            var t = SqliteTestDb.NewTransaction(SqliteTestDb.NewCategory(), SqliteTestDb.NewUser(), amount);
            context.Transactions.Add(t);
            await context.SaveChangesAsync();
            id = t.Id;
        }

        await using var reread = db.CreateContext();
        (await reread.Transactions.AsNoTracking().SingleAsync(t => t.Id == id)).AmountMinor.Should().Be(amount);
    }

    [Fact]
    public async Task Timestamps_AreReadBackAsUtc()
    {
        using var db = new SqliteTestDb();
        var when = new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        int id;
        await using (var context = db.CreateContext())
        {
            var t = SqliteTestDb.NewTransaction(SqliteTestDb.NewCategory(), SqliteTestDb.NewUser(), at: when);
            context.Transactions.Add(t);
            await context.SaveChangesAsync();
            id = t.Id;
        }

        await using var reread = db.CreateContext();
        var read = (await reread.Transactions.AsNoTracking().SingleAsync(t => t.Id == id)).TransactionUtc;
        read.Kind.Should().Be(DateTimeKind.Utc);
        read.Should().Be(when);
    }

    [Fact]
    public async Task Timestamps_LocalValuesAreConvertedToUtcBeforeStorage()
    {
        using var db = new SqliteTestDb();
        var local = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Local);
        int id;
        await using (var context = db.CreateContext())
        {
            var t = SqliteTestDb.NewTransaction(SqliteTestDb.NewCategory(), SqliteTestDb.NewUser(), at: local);
            context.Transactions.Add(t);
            await context.SaveChangesAsync();
            id = t.Id;
        }

        await using var reread = db.CreateContext();
        var read = (await reread.Transactions.AsNoTracking().SingleAsync(t => t.Id == id)).TransactionUtc;
        read.Should().Be(local.ToUniversalTime());
    }

    // ---- delete behaviour ----
    [Fact]
    public async Task Transactions_DeletingOne_CascadesToFlagsInvestigationNotesAndStatusHistory()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        var user = SqliteTestDb.NewUser();
        var rule = SqliteTestDb.NewRule();
        var transaction = SqliteTestDb.NewTransaction(SqliteTestDb.NewCategory(), user);
        transaction.Flags.Add(new TransactionFlag { Rule = rule, Reason = "big", Points = 40 });
        transaction.Investigation = new Investigation
        {
            RiskScore = 40,
            RiskLevel = RiskLevel.Medium,
            Status = InvestigationStatus.New,
            UpdatedUtc = DateTime.UtcNow,
            Notes = { new InvestigationNote { Author = user, Text = "looked", CreatedUtc = DateTime.UtcNow } },
            StatusChanges = { new StatusChange { FromStatus = InvestigationStatus.New, ToStatus = InvestigationStatus.InReview, ChangedBy = user, ChangedUtc = DateTime.UtcNow } },
        };
        context.Transactions.Add(transaction);
        await context.SaveChangesAsync();

        context.Transactions.Remove(transaction);
        await context.SaveChangesAsync();

        (await context.Flags.CountAsync()).Should().Be(0);
        (await context.Investigations.CountAsync()).Should().Be(0);
        (await context.Notes.CountAsync()).Should().Be(0);
        (await context.StatusChanges.CountAsync()).Should().Be(0);
        (await context.FraudRules.CountAsync()).Should().Be(1, "rules are not owned by transactions");
    }

    [Fact]
    public async Task Categories_DeletingOneInUse_IsRestricted()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        var category = SqliteTestDb.NewCategory();
        context.Transactions.Add(SqliteTestDb.NewTransaction(category, SqliteTestDb.NewUser()));
        await context.SaveChangesAsync();

        await using var second = db.CreateContext();
        second.Categories.Remove(await second.Categories.SingleAsync());
        var act = () => second.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Users_DeletingOneWithAuthoredHistory_IsRestricted()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        var user = SqliteTestDb.NewUser();
        context.Transactions.Add(SqliteTestDb.NewTransaction(SqliteTestDb.NewCategory(), user));
        await context.SaveChangesAsync();

        await using var second = db.CreateContext();
        second.Users.Remove(await second.Users.SingleAsync());
        var act = () => second.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task FraudRules_DeletingOneThatFlaggedTransactions_IsRestricted()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        var rule = SqliteTestDb.NewRule();
        var transaction = SqliteTestDb.NewTransaction(SqliteTestDb.NewCategory(), SqliteTestDb.NewUser());
        transaction.Flags.Add(new TransactionFlag { Rule = rule, Reason = "big", Points = 40 });
        context.Transactions.Add(transaction);
        await context.SaveChangesAsync();

        await using var second = db.CreateContext();
        second.FraudRules.Remove(await second.FraudRules.SingleAsync());
        var act = () => second.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task UploadBatches_DeletingOne_KeepsItsTransactions()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        var user = SqliteTestDb.NewUser();
        var batch = new UploadBatch { FileName = "a.csv", UploadedBy = user, UploadedUtc = DateTime.UtcNow, RowsTotal = 1, RowsAccepted = 1 };
        var transaction = SqliteTestDb.NewTransaction(SqliteTestDb.NewCategory(), user);
        transaction.Source = TransactionSource.Upload;
        transaction.UploadBatch = batch;
        context.Transactions.Add(transaction);
        await context.SaveChangesAsync();

        context.UploadBatches.Remove(batch);
        await context.SaveChangesAsync();

        var kept = await context.Transactions.SingleAsync();
        kept.UploadBatchId.Should().BeNull();
    }

    [Fact]
    public async Task Users_DeletingOneAssignedToAnInvestigation_ClearsTheAssignment()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        var creator = SqliteTestDb.NewUser("creator");
        var assignee = SqliteTestDb.NewUser("assignee");
        var transaction = SqliteTestDb.NewTransaction(SqliteTestDb.NewCategory(), creator);
        transaction.Investigation = new Investigation { RiskScore = 40, RiskLevel = RiskLevel.Medium, Status = InvestigationStatus.New, UpdatedUtc = DateTime.UtcNow, AssignedTo = assignee };
        context.Transactions.Add(transaction);
        await context.SaveChangesAsync();

        context.Users.Remove(assignee);
        await context.SaveChangesAsync();

        (await context.Investigations.SingleAsync()).AssignedToUserId.Should().BeNull();
    }
}
