using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SampleApp.Core.Domain;
using SampleApp.Core.FraudRules;
using SampleApp.Infrastructure.Data;

namespace SampleApp.IntegrationTests.Data;

public sealed class DatabaseSeederTests
{
    // A throwaway test value, not a real credential.
    private const string TestPassword = "Test-Only-Passw0rd!";

    private sealed class CapturingLogger : ILogger<DatabaseSeeder>
    {
        public List<string> Messages { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    private static DatabaseSeeder NewSeeder(AppDbContext context, string? password, ILogger<DatabaseSeeder>? logger = null)
    {
        var settings = new Dictionary<string, string?>();
        if (password is not null)
        {
            settings["Seed:DefaultPassword"] = password;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new DatabaseSeeder(context, new PasswordHasher<User>(), configuration, logger ?? new CapturingLogger(), TimeProvider.System);
    }

    // ---- dummy users with roles Admin, Fraud Analyst, Auditor ----
    [Fact]
    public async Task SeedAsync_WithPassword_CreatesOneActiveUserPerRole()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();

        await NewSeeder(context, TestPassword).SeedAsync();

        var users = await context.Users.AsNoTracking().ToListAsync();
        users.Select(u => (u.UserName, u.Role)).Should().BeEquivalentTo(new[]
        {
            ("admin", UserRole.Admin),
            ("analyst", UserRole.FraudAnalyst),
            ("auditor", UserRole.Auditor),
        });
        users.Should().OnlyContain(u => u.IsActive);
    }

    [Fact]
    public async Task SeedAsync_StoresOnlyAHashOfThePassword()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();

        await NewSeeder(context, TestPassword).SeedAsync();

        var admin = await context.Users.AsNoTracking().SingleAsync(u => u.UserName == "admin");
        admin.PasswordHash.Should().NotBe(TestPassword).And.NotContain(TestPassword);
        new PasswordHasher<User>().VerifyHashedPassword(admin, admin.PasswordHash, TestPassword)
            .Should().Be(PasswordVerificationResult.Success);
    }

    [Fact]
    public async Task SeedAsync_NeverLogsThePassword()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        var logger = new CapturingLogger();

        await NewSeeder(context, TestPassword, logger).SeedAsync();

        logger.Messages.Should().NotBeEmpty();
        logger.Messages.Should().OnlyContain(m => !m.Contains(TestPassword));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    public async Task SeedAsync_MissingOrWeakPassword_SkipsUsersButStillSeedsReferenceData(string? password)
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        var logger = new CapturingLogger();

        await NewSeeder(context, password, logger).SeedAsync();

        (await context.Users.CountAsync()).Should().Be(0);
        (await context.FraudRules.CountAsync()).Should().Be(4);
        logger.Messages.Should().Contain(m => m.Contains("Seed:DefaultPassword", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SeedAsync_RunTwice_IsIdempotent()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        var seeder = NewSeeder(context, TestPassword);

        await seeder.SeedAsync();
        var first = (await context.Users.CountAsync(), await context.Categories.CountAsync(), await context.FraudRules.CountAsync(),
            await context.Settings.CountAsync(), await context.Transactions.CountAsync());
        await seeder.SeedAsync();
        var second = (await context.Users.CountAsync(), await context.Categories.CountAsync(), await context.FraudRules.CountAsync(),
            await context.Settings.CountAsync(), await context.Transactions.CountAsync());

        second.Should().Be(first);
    }

    [Fact]
    public async Task SeedAsync_RunTwice_DoesNotOverwriteAdminChanges()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        var seeder = NewSeeder(context, TestPassword);
        await seeder.SeedAsync();
        var rule = await context.FraudRules.SingleAsync(r => r.Type == FraudRuleType.LargeAmount);
        rule.IsEnabled = false;
        rule.Weight = 99;
        await context.SaveChangesAsync();

        await seeder.SeedAsync();

        await using var reread = db.CreateContext();
        var after = await reread.FraudRules.AsNoTracking().SingleAsync(r => r.Type == FraudRuleType.LargeAmount);
        after.IsEnabled.Should().BeFalse();
        after.Weight.Should().Be(99);
    }

    // ---- reference data ----
    [Fact]
    public async Task SeedAsync_CreatesTheExpectedCategories()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();

        await NewSeeder(context, TestPassword).SeedAsync();

        (await context.Categories.Select(c => c.Name).ToListAsync())
            .Should().Contain(new[] { "Groceries", "Travel", "Transfers", "Cash Withdrawal", "Online Shopping" });
    }

    [Fact]
    public async Task SeedAsync_CreatesOneEnabledRulePerTypeWithParametersTheEngineAccepts()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();

        await NewSeeder(context, TestPassword).SeedAsync();

        var rules = await context.FraudRules.AsNoTracking().ToListAsync();
        rules.Select(r => r.Type).Should().BeEquivalentTo(Enum.GetValues<FraudRuleType>());
        rules.Should().OnlyContain(r => r.IsEnabled && r.Weight > 0);

        // Every seeded parameter blob must parse in the engine (it throws on malformed parameters).
        var definitions = rules.Select(r => new RuleDefinition(r.Code, r.Type, r.IsEnabled, r.Weight, r.ParametersJson)).ToList();
        var probe = new TransactionInput("ACC-PROBE", "x", 1, DateTime.UtcNow, "US-NY", "Online");
        var act = () => new FraudAnalyzer().Analyze(probe, Array.Empty<TransactionInput>(), definitions, new RiskThresholds(30, 60));
        act.Should().NotThrow();
    }

    [Fact]
    public async Task SeedAsync_CreatesSystemSettingsWithSaneRiskThresholds()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();

        await NewSeeder(context, TestPassword).SeedAsync();

        var settings = await context.Settings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value);
        settings.Keys.Should().Contain(new[]
        {
            SettingKeys.RiskMediumThreshold, SettingKeys.RiskHighThreshold, SettingKeys.UploadMaxFileSizeMb,
            SettingKeys.UploadMaxRows, SettingKeys.DashboardDefaultRangeDays,
        });
        int.Parse(settings[SettingKeys.RiskMediumThreshold]).Should().BeLessThan(int.Parse(settings[SettingKeys.RiskHighThreshold]));
    }

    [Fact]
    public async Task SeedAsync_SampleTransactions_TriggerEveryRuleType()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();
        await NewSeeder(context, TestPassword).SeedAsync();

        var rules = (await context.FraudRules.AsNoTracking().ToListAsync())
            .Select(r => new RuleDefinition(r.Code, r.Type, r.IsEnabled, r.Weight, r.ParametersJson)).ToList();
        var transactions = (await context.Transactions.AsNoTracking().ToListAsync()).OrderBy(t => t.TransactionUtc).ToList();
        TransactionInput ToInput(Transaction t) => new(t.AccountId, t.CounterpartyName, t.AmountMinor, t.TransactionUtc, t.Location, t.Channel);

        var firedCodes = new HashSet<string>();
        foreach (var transaction in transactions)
        {
            var history = transactions
                .Where(h => h.AccountId == transaction.AccountId && h.TransactionUtc < transaction.TransactionUtc)
                .Select(ToInput).ToList();
            var result = new FraudAnalyzer().Analyze(ToInput(transaction), history, rules, new RiskThresholds(30, 60));
            foreach (var flag in result.Flags)
            {
                firedCodes.Add(flag.RuleCode);
            }
        }

        firedCodes.Should().BeEquivalentTo(rules.Select(r => r.Code), "each rule type needs at least one sample transaction that triggers it");
        transactions.Should().HaveCountGreaterThan(rules.Count, "the samples also include clean transactions");
    }

    [Fact]
    public async Task SeedAsync_SampleTransactions_AreUtcWithValidReferences()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();

        await NewSeeder(context, TestPassword).SeedAsync();

        var transactions = await context.Transactions.AsNoTracking().ToListAsync();
        transactions.Should().NotBeEmpty();
        transactions.Should().OnlyContain(t => t.TransactionUtc.Kind == DateTimeKind.Utc && t.AmountMinor > 0 && t.CategoryId > 0 && t.CreatedByUserId > 0);
    }

    [Fact]
    public async Task SeedAsync_WithoutPassword_SkipsSampleTransactionsBecauseThereIsNoCreatingUser()
    {
        using var db = new SqliteTestDb();
        await using var context = db.CreateContext();

        await NewSeeder(context, null).SeedAsync();

        (await context.Transactions.CountAsync()).Should().Be(0);
    }
}
