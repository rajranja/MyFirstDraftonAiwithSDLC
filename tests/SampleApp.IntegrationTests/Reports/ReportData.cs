using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Reports;

/// <summary>Seeds known transactions, flags and investigations directly, so report figures can be checked by hand.</summary>
internal sealed class ReportData
{
    private readonly AuthAppFactory _factory;

    public ReportData(AuthAppFactory factory) => _factory = factory;

    /// <param name="rules">Codes of the seeded rules that flagged the transaction. None means a clean transaction.</param>
    /// <param name="investigation">Risk level, score and status. Null means no investigation (a clean transaction).</param>
    public async Task<int> AddAsync(
        string account,
        DateTime utc,
        string[]? rules = null,
        (RiskLevel Level, int Score, InvestigationStatus Status)? investigation = null,
        string? counterparty = "Shop",
        long amountMinor = 12_345,
        string location = "US")
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.Users.Select(u => u.Id).FirstAsync();
        var categoryId = await db.Categories.OrderBy(c => c.Id).Select(c => c.Id).FirstAsync();
        var transaction = new Transaction
        {
            AccountId = account,
            CounterpartyName = counterparty,
            CategoryId = categoryId,
            AmountMinor = amountMinor,
            Currency = "USD",
            TransactionUtc = DateTime.SpecifyKind(utc, DateTimeKind.Utc),
            Location = location,
            Channel = "Online",
            Source = TransactionSource.Manual,
            CreatedByUserId = userId,
            CreatedUtc = DateTime.UtcNow,
        };
        foreach (var code in rules ?? [])
        {
            var ruleId = await db.FraudRules.Where(r => r.Code == code).Select(r => r.Id).SingleAsync();
            transaction.Flags.Add(new TransactionFlag { FraudRuleId = ruleId, Reason = "test", Points = 10 });
        }

        if (investigation is { } i)
        {
            transaction.Investigation = new Investigation { RiskLevel = i.Level, RiskScore = i.Score, Status = i.Status, UpdatedUtc = DateTime.UtcNow };
        }

        db.Transactions.Add(transaction);
        await db.SaveChangesAsync();
        return transaction.Id;
    }

    public async Task SetSettingAsync(string key, string value)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Settings.Where(s => s.Key == key).ExecuteUpdateAsync(s => s.SetProperty(x => x.Value, value));
    }
}
