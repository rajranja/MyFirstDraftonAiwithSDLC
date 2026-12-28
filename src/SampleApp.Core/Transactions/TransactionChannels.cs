namespace SampleApp.Core.Transactions;

public static class TransactionChannels
{
    public static readonly IReadOnlyList<string> All = new[] { "Online", "Mobile", "ATM", "Branch", "POS" };

    public static bool IsValid(string? channel) =>
        channel is not null && All.Contains(channel, StringComparer.Ordinal);
}
