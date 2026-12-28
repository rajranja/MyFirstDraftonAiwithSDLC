using SampleApp.Core.Domain;

namespace SampleApp.Core.Transactions;

/// <summary>Result of saving or re-analysing a transaction. <see cref="Level"/> is null when the transaction is clean.</summary>
public sealed record TransactionOutcome(int TransactionId, int Score, RiskLevel? Level, int FlagCount)
{
    public bool IsClean => FlagCount == 0;
}
