using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SampleApp.Core.Domain;

namespace SampleApp.Infrastructure.Data;

/// <summary>
/// Inserts dummy reference data and sample records. Idempotent: it only adds what is missing and never
/// overwrites what an admin changed. Dummy users need <c>Seed:DefaultPassword</c> (user-secrets or environment).
/// </summary>
public sealed class DatabaseSeeder
{
    public const string PasswordSettingKey = "Seed:DefaultPassword";
    public const int MinimumPasswordLength = 8;
    private const string SampleRefPrefix = "SEED-";

    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _hasher;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DatabaseSeeder> _logger;
    private readonly TimeProvider _time;

    public DatabaseSeeder(
        AppDbContext db,
        IPasswordHasher<User> hasher,
        IConfiguration configuration,
        ILogger<DatabaseSeeder> logger,
        TimeProvider time)
    {
        _db = db;
        _hasher = hasher;
        _configuration = configuration;
        _logger = logger;
        _time = time;
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await SeedCategoriesAsync(cancellationToken);
        await SeedRulesAsync(cancellationToken);
        await SeedSettingsAsync(cancellationToken);
        var usersAvailable = await SeedUsersAsync(cancellationToken);
        if (usersAvailable)
        {
            await SeedSampleTransactionsAsync(cancellationToken);
        }
    }

    private async Task SeedCategoriesAsync(CancellationToken ct)
    {
        var wanted = new (string Name, string Description)[]
        {
            ("Groceries", "Supermarkets and food shops"),
            ("Travel", "Flights, hotels and transport"),
            ("Transfers", "Account-to-account transfers"),
            ("Cash Withdrawal", "ATM and branch cash withdrawals"),
            ("Online Shopping", "E-commerce purchases"),
            ("Utilities", "Energy, water and telecom bills"),
        };
        var existing = (await _db.Categories.Select(c => c.Name).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, description) in wanted.Where(w => !existing.Contains(w.Name)))
        {
            _db.Categories.Add(new TransactionCategory { Name = name, Description = description, IsActive = true });
        }

        await _db.SaveChangesAsync(ct);
    }

    private async Task SeedRulesAsync(CancellationToken ct)
    {
        var wanted = new[]
        {
            new FraudRule
            {
                Code = "LARGE_AMOUNT", Name = "Large amount", Type = FraudRuleType.LargeAmount, Weight = 40, IsEnabled = true,
                Description = "Flags a transaction at or above the amount threshold (10,000.00).",
                ParametersJson = """{"thresholdMinor":1000000}""",
            },
            new FraudRule
            {
                Code = "REPEATED_TXN", Name = "Repeated transaction", Type = FraudRuleType.RepeatedTransaction, Weight = 25, IsEnabled = true,
                Description = "Flags 3 or more identical transactions (account, amount, counterparty) within 10 minutes.",
                ParametersJson = """{"minCount":3,"windowMinutes":10}""",
            },
            new FraudRule
            {
                Code = "STRUCTURING", Name = "Suspicious pattern (structuring)", Type = FraudRuleType.SuspiciousPattern, Weight = 30, IsEnabled = true,
                Description = "Flags 3 amounts between 90% and 100% of the large-amount threshold within 24 hours.",
                ParametersJson = """{"thresholdMinor":1000000,"lowerPercent":90,"minCount":3,"windowHours":24}""",
            },
            new FraudRule
            {
                Code = "UNUSUAL_LOCATION", Name = "Unusual location", Type = FraudRuleType.UnusualLocation, Weight = 20, IsEnabled = true,
                Description = "Flags a high-risk location, or a location that differs from the account's usual one.",
                ParametersJson = """{"highRiskLocations":["XX-OFFSHORE","KP-PYO","SY-DAM"],"minHistory":3}""",
            },
        };
        var existing = (await _db.FraudRules.Select(r => r.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _db.FraudRules.AddRange(wanted.Where(r => !existing.Contains(r.Code)));
        await _db.SaveChangesAsync(ct);
    }

    private async Task SeedSettingsAsync(CancellationToken ct)
    {
        var wanted = new (string Key, string Value, string Description)[]
        {
            (SettingKeys.RiskMediumThreshold, "30", "Risk score at or above which a transaction is Medium risk."),
            (SettingKeys.RiskHighThreshold, "60", "Risk score at or above which a transaction is High risk."),
            (SettingKeys.UploadMaxFileSizeMb, "5", "Maximum upload file size in megabytes."),
            (SettingKeys.UploadMaxRows, "5000", "Maximum rows accepted in one upload."),
            (SettingKeys.DashboardDefaultRangeDays, "30", "Default dashboard date range in days."),
        };
        var existing = (await _db.Settings.Select(s => s.Key).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, value, description) in wanted.Where(w => !existing.Contains(w.Key)))
        {
            _db.Settings.Add(new SystemSetting { Key = key, Value = value, Description = description });
        }

        await _db.SaveChangesAsync(ct);
    }

    /// <returns>True when the dummy users exist after this call.</returns>
    private async Task<bool> SeedUsersAsync(CancellationToken ct)
    {
        var password = _configuration[PasswordSettingKey];
        if (string.IsNullOrEmpty(password) || password.Length < MinimumPasswordLength)
        {
            _logger.LogWarning(
                "{SettingKey} is not set or is shorter than {MinimumLength} characters; dummy users and sample transactions were not seeded",
                PasswordSettingKey,
                MinimumPasswordLength);
            return await _db.Users.AnyAsync(ct);
        }

        var wanted = new (string UserName, string DisplayName, UserRole Role)[]
        {
            ("admin", "Alex Admin", UserRole.Admin),
            ("analyst", "Fran Analyst", UserRole.FraudAnalyst),
            ("auditor", "Avery Auditor", UserRole.Auditor),
        };
        var existing = (await _db.Users.Select(u => u.UserName).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = 0;
        foreach (var (userName, displayName, role) in wanted.Where(w => !existing.Contains(w.UserName)))
        {
            var user = new User { UserName = userName, DisplayName = displayName, Role = role, IsActive = true, CreatedUtc = _time.GetUtcNow().UtcDateTime };
            user.PasswordHash = _hasher.HashPassword(user, password);
            _db.Users.Add(user);
            added++;
        }

        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Seeded {Count} dummy users", added);
        return true;
    }

    private async Task SeedSampleTransactionsAsync(CancellationToken ct)
    {
        if (await _db.Transactions.AnyAsync(t => t.ExternalRef != null && t.ExternalRef.StartsWith(SampleRefPrefix), ct))
        {
            return;
        }

        var creator = await _db.Users.OrderBy(u => u.Id).FirstOrDefaultAsync(u => u.Role == UserRole.Admin, ct)
            ?? await _db.Users.OrderBy(u => u.Id).FirstAsync(ct);
        var categories = await _db.Categories.ToDictionaryAsync(c => c.Name, StringComparer.OrdinalIgnoreCase, ct);
        var now = _time.GetUtcNow().UtcDateTime;
        var day = new DateTime(now.Year, now.Month, now.Day, 0, 0, 0, DateTimeKind.Utc).AddDays(-5);
        var n = 0;

        Transaction Make(string account, string? counterparty, long amountMinor, string category, DateTime at, string location, string channel) => new()
        {
            ExternalRef = $"{SampleRefPrefix}{++n:000}",
            AccountId = account,
            CounterpartyName = counterparty,
            Category = categories[category],
            AmountMinor = amountMinor,
            Currency = "USD",
            TransactionUtc = at,
            Location = location,
            Channel = channel,
            Source = TransactionSource.Manual,
            CreatedBy = creator,
            CreatedUtc = now,
        };

        var samples = new List<Transaction>
        {
            // Clean everyday activity.
            Make("ACC-1001", "Fresh Market", 54_20, "Groceries", day.AddHours(9), "US-NY", "Branch"),
            Make("ACC-1001", "City Utilities", 112_75, "Utilities", day.AddHours(10), "US-NY", "Online"),

            // LARGE_AMOUNT: one very large transfer.
            Make("ACC-2001", "Harbor Holdings", 25_000_00, "Transfers", day.AddHours(11), "US-NY", "Online"),

            // REPEATED_TXN: the same purchase three times in five minutes.
            Make("ACC-1001", "Corner Cafe", 49_99, "Online Shopping", day.AddHours(14), "US-NY", "Online"),
            Make("ACC-1001", "Corner Cafe", 49_99, "Online Shopping", day.AddHours(14).AddMinutes(2), "US-NY", "Online"),
            Make("ACC-1001", "Corner Cafe", 49_99, "Online Shopping", day.AddHours(14).AddMinutes(5), "US-NY", "Online"),

            // STRUCTURING: three amounts just under the 10,000.00 threshold in one day.
            Make("ACC-3001", "Northwind Ltd", 9_500_00, "Transfers", day.AddDays(1).AddHours(8), "US-CA", "Online"),
            Make("ACC-3001", "Contoso Ltd", 9_400_00, "Transfers", day.AddDays(1).AddHours(12), "US-CA", "Online"),
            Make("ACC-3001", "Fabrikam Ltd", 9_600_00, "Transfers", day.AddDays(1).AddHours(16), "US-CA", "Online"),

            // UNUSUAL_LOCATION: an account that always transacts in one city, then appears elsewhere.
            Make("ACC-4001", "Fresh Market", 61_10, "Groceries", day.AddDays(-3).AddHours(9), "US-TX", "Branch"),
            Make("ACC-4001", "Fresh Market", 47_85, "Groceries", day.AddDays(-2).AddHours(9), "US-TX", "Branch"),
            Make("ACC-4001", "City Utilities", 98_40, "Utilities", day.AddDays(-1).AddHours(9), "US-TX", "Online"),
            Make("ACC-4001", "Fresh Market", 52_30, "Groceries", day.AddHours(9), "US-TX", "Branch"),
            Make("ACC-4001", "Euro Travel", 780_00, "Travel", day.AddDays(2).AddHours(7), "FR-PAR", "Online"),

            // UNUSUAL_LOCATION: a high-risk location on a brand-new account.
            Make("ACC-5001", "Offshore Exchange", 320_00, "Cash Withdrawal", day.AddDays(2).AddHours(13), "XX-OFFSHORE", "ATM"),
        };

        _db.Transactions.AddRange(samples);
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Seeded {Count} sample transactions", samples.Count);
    }
}
