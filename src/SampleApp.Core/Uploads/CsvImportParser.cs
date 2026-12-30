using System.Globalization;
using System.Text;
using SampleApp.Core.Transactions;

namespace SampleApp.Core.Uploads;

/// <summary>
/// Pure CSV reader and row validator (no files, no database). Structural problems reject the whole file;
/// bad rows are reported with their row number (the header is row 1) and the good rows are returned.
/// Cells that start with = + - @ are kept as plain text; they are neutralised when exported.
/// </summary>
public static class CsvImportParser
{
    private const int MaxAccountIdLength = 50;
    private const int MaxLocationLength = 100;
    private const int MaxCounterpartyLength = 200;
    private const int MaxExternalRefLength = 100;
    private const decimal MaxAmount = 1_000_000_000_000m;
    private const int MaxEchoedLength = 40;

    private static readonly string[] DateFormats =
    {
        "yyyy-MM-dd",
        "yyyy-MM-dd HH:mm",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-ddTHH:mm",
        "yyyy-MM-ddTHH:mm:ss",
        "yyyy-MM-ddTHH:mmK",
        "yyyy-MM-ddTHH:mm:ssK",
        "yyyy-MM-ddTHH:mm:ss.FFFFFFFK",
    };

    public static ParsedImport Parse(string text, int maxRows, IReadOnlyDictionary<string, int> activeCategories, DateTime nowUtc)
    {
        var read = ReadRecords(text);
        if (read.UnterminatedQuoteAtRow is { } badRow)
        {
            return ParsedImport.Structural($"The file has an opening quote that is never closed (check from row {badRow}).");
        }

        var rows = read.Records.Select((cells, index) => new SourceRow(index + 1, cells)).ToList();
        return ParseRows(rows, maxRows, activeCategories, nowUtc);
    }

    /// <summary>
    /// Validates rows that were already split into cells (from CSV or from a spreadsheet). The first non-blank row is the
    /// header; the rest are data. Row numbers in messages are <see cref="SourceRow.Number"/>.
    /// </summary>
    public static ParsedImport ParseRows(IReadOnlyList<SourceRow> rows, int maxRows, IReadOnlyDictionary<string, int> activeCategories, DateTime nowUtc)
    {
        var headerIndex = -1;
        for (var i = 0; i < rows.Count; i++)
        {
            if (!IsBlank(rows[i].Cells))
            {
                headerIndex = i;
                break;
            }
        }

        if (headerIndex < 0)
        {
            return ParsedImport.Structural("The file is empty.");
        }

        var headerResult = ReadHeader(rows[headerIndex].Cells);
        if (headerResult.Error is not null)
        {
            return ParsedImport.Structural(headerResult.Error);
        }

        var columns = headerResult.Columns!;
        var dataRows = rows.Skip(headerIndex + 1).Where(r => !IsBlank(r.Cells)).ToList();
        if (dataRows.Count == 0)
        {
            return ParsedImport.Structural("The file has a header but no data rows.");
        }

        if (dataRows.Count > maxRows)
        {
            return ParsedImport.Structural($"The file has more than {maxRows} rows. Split it into smaller files and upload them separately.");
        }

        var accepted = new List<ParsedRow>();
        var rejected = new List<ImportRowError>();
        var seenRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var minimumCells = columns.RequiredIndexes.Max() + 1;

        foreach (var row in dataRows)
        {
            var rowNumber = row.Number;
            var cells = row.Cells;

            if (cells.Length < minimumCells || cells.Length > columns.Count)
            {
                rejected.Add(new ImportRowError(rowNumber,
                    $"Row has {cells.Length} columns but the header has {columns.Count} (expected at least {minimumCells})."));
                continue;
            }

            var errors = new List<string>();
            var transaction = ValidateRow(cells, columns, activeCategories, nowUtc, errors, out var externalRef);
            if (transaction is not null && externalRef is not null && !seenRefs.Add(externalRef))
            {
                errors.Add($"ExternalRef '{Echo(externalRef)}' appears earlier in this file.");
                transaction = null;
            }

            if (errors.Count > 0 || transaction is null)
            {
                rejected.Add(new ImportRowError(rowNumber, string.Join(" ", errors)));
            }
            else
            {
                accepted.Add(new ParsedRow(rowNumber, transaction, externalRef));
            }
        }

        return new ParsedImport(null, dataRows.Count, accepted, rejected);
    }

    private sealed record Header(Dictionary<string, int> Index, int Count)
    {
        public IEnumerable<int> RequiredIndexes => CsvTemplate.RequiredColumns.Select(c => Index[c]);

        public int? Find(string name) => Index.TryGetValue(name, out var i) ? i : null;
    }

    private sealed record HeaderResult(Header? Columns, string? Error);

    private static HeaderResult ReadHeader(string[] cells)
    {
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < cells.Length; i++)
        {
            var name = cells[i].Trim();
            if (name.Length == 0)
            {
                continue;
            }

            if (!index.TryAdd(name, i))
            {
                return new HeaderResult(null, $"Column '{Echo(name)}' appears more than once in the header.");
            }
        }

        var missing = CsvTemplate.RequiredColumns.Where(c => !index.ContainsKey(c)).ToList();
        if (missing.Count > 0)
        {
            return new HeaderResult(null,
                $"The file is missing required column(s): {string.Join(", ", missing)}. Download the template for the expected format.");
        }

        // Canonical names, so lookups by CsvTemplate names work whatever case the file used.
        return new HeaderResult(new Header(index, cells.Length), null);
    }

    private static NewTransaction? ValidateRow(
        string[] cells,
        Header columns,
        IReadOnlyDictionary<string, int> activeCategories,
        DateTime nowUtc,
        List<string> errors,
        out string? externalRef)
    {
        string Cell(string name) => columns.Find(name) is { } i && i < cells.Length ? cells[i].Trim() : string.Empty;

        var accountId = Cell("AccountId");
        if (accountId.Length == 0)
        {
            errors.Add("AccountId is required.");
        }
        else if (accountId.Length > MaxAccountIdLength)
        {
            errors.Add($"AccountId is too long (maximum {MaxAccountIdLength} characters).");
        }

        var when = default(DateTime);
        var dateText = Cell("TransactionDate");
        if (dateText.Length == 0)
        {
            errors.Add("TransactionDate is required.");
        }
        else if (!DateTime.TryParseExact(dateText, DateFormats, CultureInfo.InvariantCulture,
                     DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out when))
        {
            errors.Add("TransactionDate is not a valid date (use yyyy-MM-dd or yyyy-MM-ddTHH:mm:ssZ).");
        }
        else if (when > nowUtc)
        {
            errors.Add("TransactionDate cannot be in the future.");
        }

        long amountMinor = 0;
        var amountText = Cell("Amount");
        if (amountText.Length == 0)
        {
            errors.Add("Amount is required.");
        }
        else if (!decimal.TryParse(amountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
        {
            errors.Add("Amount is not a valid number.");
        }
        else if (amount <= 0)
        {
            errors.Add("Amount must be greater than zero.");
        }
        else if (amount > MaxAmount)
        {
            errors.Add("Amount is too large.");
        }
        else if (!Money.TryToMinor(amount, out amountMinor))
        {
            errors.Add("Amount can have at most two decimal places.");
        }

        var currency = Cell("Currency");
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetter))
        {
            errors.Add("Currency must be a three-letter code, for example USD.");
        }

        var categoryName = Cell("Category");
        var categoryId = 0;
        if (categoryName.Length == 0)
        {
            errors.Add("Category is required.");
        }
        else if (!activeCategories.TryGetValue(categoryName, out categoryId))
        {
            errors.Add($"Category '{Echo(categoryName)}' does not exist or is inactive.");
        }

        var location = Cell("Location");
        if (location.Length == 0)
        {
            errors.Add("Location is required.");
        }
        else if (location.Length > MaxLocationLength)
        {
            errors.Add($"Location is too long (maximum {MaxLocationLength} characters).");
        }

        var channelText = Cell("Channel");
        var channel = TransactionChannels.All.FirstOrDefault(c => string.Equals(c, channelText, StringComparison.OrdinalIgnoreCase));
        if (channelText.Length == 0)
        {
            errors.Add("Channel is required.");
        }
        else if (channel is null)
        {
            errors.Add($"Channel must be one of: {string.Join(", ", TransactionChannels.All)}.");
        }

        var counterparty = Cell("Counterparty");
        if (counterparty.Length > MaxCounterpartyLength)
        {
            errors.Add($"Counterparty is too long (maximum {MaxCounterpartyLength} characters).");
        }

        var reference = Cell("ExternalRef");
        if (reference.Length > MaxExternalRefLength)
        {
            errors.Add($"ExternalRef is too long (maximum {MaxExternalRefLength} characters).");
        }

        externalRef = reference.Length == 0 ? null : reference;
        if (errors.Count > 0)
        {
            return null;
        }

        return new NewTransaction(
            accountId,
            counterparty.Length == 0 ? null : counterparty,
            categoryId,
            amountMinor,
            currency.ToUpperInvariant(),
            DateTime.SpecifyKind(when, DateTimeKind.Utc),
            location,
            channel!);
    }

    private static string Echo(string value) =>
        value.Length <= MaxEchoedLength ? value : value[..MaxEchoedLength] + "...";

    private static bool IsBlank(string[] record) => record.Length == 1 && record[0].Trim().Length == 0;

    private sealed record ReadResult(List<string[]> Records, int? UnterminatedQuoteAtRow);

    /// <summary>RFC 4180 reader: quoted fields may contain commas, doubled quotes and line breaks. Handles CRLF, LF and CR.</summary>
    private static ReadResult ReadRecords(string text)
    {
        var records = new List<string[]>();
        var cells = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var fieldStarted = false;
        var quoteOpenedAtRecord = 0;

        var span = text.AsSpan();
        if (span.Length > 0 && span[0] == '\uFEFF')
        {
            span = span[1..];
        }

        void EndField()
        {
            cells.Add(field.ToString());
            field.Clear();
            fieldStarted = false;
        }

        void EndRecord()
        {
            EndField();
            records.Add(cells.ToArray());
            cells.Clear();
        }

        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < span.Length && span[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case '"' when !fieldStarted:
                    inQuotes = true;
                    fieldStarted = true;
                    quoteOpenedAtRecord = records.Count + 1;
                    break;
                case ',':
                    EndField();
                    break;
                case '\r':
                    if (i + 1 < span.Length && span[i + 1] == '\n')
                    {
                        i++;
                    }

                    EndRecord();
                    break;
                case '\n':
                    EndRecord();
                    break;
                default:
                    field.Append(c);
                    fieldStarted = true;
                    break;
            }
        }

        if (inQuotes)
        {
            return new ReadResult(records, quoteOpenedAtRecord);
        }

        if (fieldStarted || field.Length > 0 || cells.Count > 0)
        {
            EndRecord();
        }

        return new ReadResult(records, null);
    }
}
