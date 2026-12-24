using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace SampleApp.IntegrationTests.Data;

public sealed class MigrationTests
{
    [Fact]
    public void Migrate_OnEmptyDatabase_AppliesAllMigrations()
    {
        using var db = new SqliteTestDb(migrate: false);
        using var context = db.CreateContext();

        context.Database.Migrate();

        context.Database.GetPendingMigrations().Should().BeEmpty();
        context.Database.GetAppliedMigrations().Should().NotBeEmpty();
    }

    [Fact]
    public void Model_HasNoChangesMissingFromMigrations()
    {
        using var db = new SqliteTestDb(migrate: false);
        using var context = db.CreateContext();

        context.Database.HasPendingModelChanges().Should().BeFalse("every model change needs a migration");
    }

    [Fact]
    public void Migrate_CreatesAllExpectedTables()
    {
        using var db = new SqliteTestDb();
        using var command = db.Connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
        var tables = new List<string>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                tables.Add(reader.GetString(0));
            }
        }

        tables.Should().Contain(new[]
        {
            "Users", "TransactionCategories", "Transactions", "UploadBatches", "FraudRules",
            "TransactionFlags", "Investigations", "InvestigationNotes", "StatusChanges", "SystemSettings",
        });
    }

    [Theory]
    [InlineData("IX_Transactions_AccountId_TransactionUtc")]
    [InlineData("IX_Transactions_TransactionUtc")]
    [InlineData("IX_Investigations_Status_RiskLevel")]
    public void Migrate_CreatesQueryIndexes(string indexName)
    {
        using var db = new SqliteTestDb();
        using var command = db.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = $name";
        command.Parameters.AddWithValue("$name", indexName);

        ((long)command.ExecuteScalar()!).Should().Be(1);
    }
}
