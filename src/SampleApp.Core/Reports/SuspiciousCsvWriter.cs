using System.Globalization;
using System.Text;

namespace SampleApp.Core.Reports;

/// <summary>
/// Builds the suspicious-activity CSV. Text cells that a spreadsheet could read as a formula (leading
/// = + - @, tab or carriage return) get a leading apostrophe, so they open as plain text.
/// Cells the system generates itself (ids, amounts, dates, scores) are written as they are.
/// </summary>
public static class SuspiciousCsvWriter
{
    public static readonly string[] Header =
    [
        "TransactionId", "DateUtc", "AccountId", "Counterparty", "Category", "Amount", "Currency",
        "Location", "Channel", "RiskScore", "RiskLevel", "Status", "Rules",
    ];

    public static string Write(IEnumerable<SuspiciousRow> rows)
    {
        var text = new StringBuilder();
        AppendLine(text, Header);
        foreach (var row in rows)
        {
            AppendLine(text,
            [
                row.TransactionId.ToString(CultureInfo.InvariantCulture),
                row.TransactionUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                Neutralise(row.AccountId),
                Neutralise(row.Counterparty),
                Neutralise(row.Category),
                (row.AmountMinor / 100m).ToString("F2", CultureInfo.InvariantCulture),
                Neutralise(row.Currency),
                Neutralise(row.Location),
                Neutralise(row.Channel),
                row.RiskScore.ToString(CultureInfo.InvariantCulture),
                row.RiskLevel.ToString(),
                row.Status.ToString(),
                Neutralise(row.Rules),
            ]);
        }

        return text.ToString();
    }

    /// <summary>Prefixes an apostrophe to text that starts like a spreadsheet formula.</summary>
    public static string Neutralise(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + value : value;
    }

    private static void AppendLine(StringBuilder text, IReadOnlyList<string> cells)
    {
        for (var i = 0; i < cells.Count; i++)
        {
            if (i > 0)
            {
                text.Append(',');
            }

            text.Append(Quote(cells[i]));
        }

        text.Append("\r\n");
    }

    private static string Quote(string cell) =>
        cell.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + cell.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : cell;
}
