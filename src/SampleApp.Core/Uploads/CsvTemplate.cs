namespace SampleApp.Core.Uploads;

public static class CsvTemplate
{
    public static readonly IReadOnlyList<string> RequiredColumns =
        new[] { "AccountId", "TransactionDate", "Amount", "Currency", "Category", "Location", "Channel" };

    public static readonly IReadOnlyList<string> OptionalColumns = new[] { "ExternalRef", "Counterparty" };

    /// <summary>The downloadable template: the header row and one example row.</summary>
    public static string Content =>
        string.Join(',', RequiredColumns.Concat(OptionalColumns)) + "\r\n" +
        "ACC-1001,2026-01-15T10:30:00Z,125.50,USD,Groceries,US-NYC,Online,REF-0001,Corner Shop\r\n";
}
