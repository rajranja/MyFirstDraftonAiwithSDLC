namespace SampleApp.Core.Transactions;

/// <summary>A validated manual transaction. Amount is in minor units; the time is UTC.</summary>
public sealed record NewTransaction(
    string AccountId,
    string? CounterpartyName,
    int CategoryId,
    long AmountMinor,
    string Currency,
    DateTime TransactionUtc,
    string Location,
    string Channel);
