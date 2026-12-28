namespace SampleApp.Core.Transactions;

/// <summary>Masks account ids for logs: only the last four characters are kept.</summary>
public static class AccountMask
{
    public static string Mask(string? accountId)
    {
        if (string.IsNullOrEmpty(accountId))
        {
            return "****";
        }

        return accountId.Length <= 4 ? "****" : "****" + accountId[^4..];
    }
}
