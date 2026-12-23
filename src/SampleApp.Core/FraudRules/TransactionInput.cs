namespace SampleApp.Core.FraudRules;

/// <summary>Minimal transaction facts the rule engine needs. Amount is in minor units (cents).</summary>
public sealed record TransactionInput(
    string AccountId,
    string? CounterpartyName,
    long AmountMinor,
    DateTime TransactionUtc,
    string Location,
    string Channel);
