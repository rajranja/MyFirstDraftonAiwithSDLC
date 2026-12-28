using System.Globalization;

namespace SampleApp.Core.Transactions;

public static class Money
{
    private const decimal MaxAmount = 1_000_000_000_000_000m; // keeps amount x 100 far inside long

    /// <summary>Converts a decimal amount to minor units. Returns false if it has more than two decimals or overflows.</summary>
    public static bool TryToMinor(decimal amount, out long minor)
    {
        minor = 0;
        if (Math.Abs(amount) > MaxAmount)
        {
            return false;
        }

        var scaled = amount * 100m;
        if (scaled != decimal.Truncate(scaled))
        {
            return false;
        }

        minor = (long)scaled;
        return true;
    }

    public static string Format(long minor) => (minor / 100m).ToString("N2", CultureInfo.InvariantCulture);
}
