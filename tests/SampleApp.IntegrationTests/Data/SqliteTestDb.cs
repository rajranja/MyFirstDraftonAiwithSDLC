using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;

namespace SampleApp.IntegrationTests.Data;

/// <summary>
/// SQLite in-memory database whose connection stays open for the lifetime of the test (otherwise the database disappears).
/// Never uses the EF InMemory provider. The schema comes from the real migrations.
/// </summary>
public sealed class SqliteTestDb : IDisposable
{
    private readonly SqliteConnection _connection;

    public SqliteTestDb(bool migrate = true)
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        if (migrate)
        {
            using var context = CreateContext();
            context.Database.Migrate();
        }
    }

    public SqliteConnection Connection => _connection;

    public AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);

    public void Dispose() => _connection.Dispose();

    // ---- helpers that give each test its own data ----
    public static User NewUser(string name = "user1", UserRole role = UserRole.FraudAnalyst) => new()
    {
        UserName = name,
        DisplayName = name,
        PasswordHash = "hash",
        Role = role,
        IsActive = true,
        CreatedUtc = DateTime.UtcNow,
    };

    public static TransactionCategory NewCategory(string name = "Groceries") => new() { Name = name, IsActive = true };

    public static Transaction NewTransaction(TransactionCategory category, User user, long amount = 12_345, DateTime? at = null) => new()
    {
        AccountId = "ACC-1",
        CounterpartyName = "Acme",
        Category = category,
        AmountMinor = amount,
        Currency = "USD",
        TransactionUtc = at ?? new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc),
        Location = "US-NY",
        Channel = "Online",
        Source = TransactionSource.Manual,
        CreatedBy = user,
        CreatedUtc = DateTime.UtcNow,
    };

    public static FraudRule NewRule(string code = "LARGE") => new()
    {
        Code = code,
        Name = code,
        Description = "d",
        Type = FraudRuleType.LargeAmount,
        ParametersJson = "{}",
        Weight = 10,
        IsEnabled = true,
    };
}
