using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace SampleApp.Core.Uploads;

/// <summary>
/// Reads the first visible sheet of an .xlsx workbook into plain text rows, using only the .NET base library.
/// An .xlsx is a zip of XML parts; this reads just the workbook, its relationships, the shared strings, the styles
/// (to tell dates from numbers) and one sheet. Nothing is written to disk and no formulas are evaluated: cached
/// results are used. Untrusted input is handled strictly: no DTDs or entities, a cap on entries, on unpacked bytes
/// (checked while reading, not just from the archive's own claims) and on total cells.
/// </summary>
public static class XlsxReader
{
    private const string NotWorkbook = "The file is not a valid Excel (.xlsx) workbook.";
    private const string Damaged = "The workbook could not be read. It may be damaged.";
    private const string TooLarge = "The workbook is too large once unpacked.";
    private const string TooComplex = "The workbook is too complex to read.";
    private const string NoSheet = "The workbook has no visible sheet.";
    private const string TooManyColumns = "The sheet has more columns than Excel allows. The file may be damaged.";

    private const int MaxColumns = 16_384;
    private const int MaxRowNumber = 1_048_576;
    private const int MaxStyles = 65_536;
    private const double MaxDateSerial = 2_958_465;

    private sealed class ReadFailure : Exception
    {
        public ReadFailure(string message)
            : base(message)
        {
        }
    }

    public static XlsxReadResult Read(byte[] data, int maxDataRows, XlsxLimits? limits = null)
    {
        limits ??= new XlsxLimits();
        ZipArchive archive;
        try
        {
            archive = new ZipArchive(new MemoryStream(data, writable: false), ZipArchiveMode.Read);
        }
        catch (InvalidDataException)
        {
            return XlsxReadResult.Fail(NotWorkbook);
        }

        using (archive)
        {
            try
            {
                return ReadWorkbook(archive, maxDataRows, limits);
            }
            catch (ReadFailure failure)
            {
                return XlsxReadResult.Fail(failure.Message);
            }
            catch (InvalidDataException)
            {
                return XlsxReadResult.Fail(Damaged);
            }
        }
    }

    private static XlsxReadResult ReadWorkbook(ZipArchive archive, int maxDataRows, XlsxLimits limits)
    {
        if (archive.Entries.Count > limits.MaxEntries)
        {
            return XlsxReadResult.Fail(TooComplex);
        }

        var parts = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            if (!parts.TryAdd(entry.FullName, entry))
            {
                return XlsxReadResult.Fail(Damaged);
            }
        }

        if (!parts.TryGetValue("xl/workbook.xml", out var workbookEntry))
        {
            return XlsxReadResult.Fail(NotWorkbook);
        }

        var workbook = Guarded(workbookEntry, limits.MaxSmallPartBytes, ReadWorkbookXml);
        var relationships = parts.TryGetValue("xl/_rels/workbook.xml.rels", out var relsEntry)
            ? Guarded(relsEntry, limits.MaxSmallPartBytes, ReadRelationships)
            : new Dictionary<string, (string Type, string Target)>();

        var sheet = workbook.Sheets.FirstOrDefault(s => !s.Hidden);
        if (sheet is null)
        {
            return XlsxReadResult.Fail(NoSheet);
        }

        if (!relationships.TryGetValue(sheet.RelationshipId, out var sheetRelationship))
        {
            return XlsxReadResult.Fail(Damaged);
        }

        var sheetPath = ResolvePath(sheetRelationship.Target);
        if (!parts.TryGetValue(sheetPath, out var sheetEntry))
        {
            return XlsxReadResult.Fail(Damaged);
        }

        var sharedPath = relationships.Values.FirstOrDefault(r => r.Type.EndsWith("/sharedStrings", StringComparison.Ordinal)).Target;
        var shared = parts.TryGetValue(sharedPath is null ? "xl/sharedStrings.xml" : ResolvePath(sharedPath), out var sharedEntry)
            ? Guarded(sharedEntry, limits.MaxSharedStringBytes, ReadSharedStrings)
            : new List<string>();

        var stylesPath = relationships.Values.FirstOrDefault(r => r.Type.EndsWith("/styles", StringComparison.Ordinal)).Target;
        var dateStyles = parts.TryGetValue(stylesPath is null ? "xl/styles.xml" : ResolvePath(stylesPath), out var stylesEntry)
            ? Guarded(stylesEntry, limits.MaxSmallPartBytes, ReadStyles)
            : Array.Empty<bool>();

        var context = new SheetContext(shared, dateStyles, workbook.Date1904, maxDataRows, limits.MaxTotalCells);
        return new XlsxReadResult(Guarded(sheetEntry, limits.MaxSheetBytes, reader => ReadSheet(reader, context)), null);
    }

    /// <summary>Opens a part with a byte cap and turns every parsing failure into a plain-language <see cref="ReadFailure"/>.</summary>
    private static T Guarded<T>(ZipArchiveEntry entry, long maxBytes, Func<XmlReader, T> read)
    {
        using var stream = new LimitedReadStream(entry.Open(), maxBytes);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = maxBytes,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            CloseInput = false,
        };

        try
        {
            using var reader = XmlReader.Create(stream, settings);
            return read(reader);
        }
        catch (Exception ex) when (ex is XmlException or IOException or InvalidDataException or FormatException or OverflowException)
        {
            throw new ReadFailure(stream.Exceeded || ex.Message.Contains("MaxCharactersInDocument", StringComparison.Ordinal) ? TooLarge : Damaged);
        }
    }

    // ---- workbook and relationships ----
    private sealed record SheetRef(string RelationshipId, bool Hidden);

    private sealed record WorkbookInfo(bool Date1904, List<SheetRef> Sheets);

    private static WorkbookInfo ReadWorkbookXml(XmlReader reader)
    {
        var date1904 = false;
        var sheets = new List<SheetRef>();
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.LocalName == "workbookPr")
            {
                date1904 = IsTrue(reader.GetAttribute("date1904"));
            }
            else if (reader.LocalName == "sheet")
            {
                var state = reader.GetAttribute("state");
                sheets.Add(new SheetRef(RelationshipIdOf(reader), state is "hidden" or "veryHidden"));
            }
        }

        return new WorkbookInfo(date1904, sheets);
    }

    private static string RelationshipIdOf(XmlReader reader)
    {
        if (reader.MoveToFirstAttribute())
        {
            do
            {
                if (reader.LocalName == "id" && reader.NamespaceURI.EndsWith("/relationships", StringComparison.Ordinal))
                {
                    var value = reader.Value;
                    reader.MoveToElement();
                    return value;
                }
            }
            while (reader.MoveToNextAttribute());
            reader.MoveToElement();
        }

        return string.Empty;
    }

    private static Dictionary<string, (string Type, string Target)> ReadRelationships(XmlReader reader)
    {
        var map = new Dictionary<string, (string Type, string Target)>(StringComparer.Ordinal);
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Relationship"
                && reader.GetAttribute("Id") is { } id && reader.GetAttribute("Target") is { } target)
            {
                map[id] = (reader.GetAttribute("Type") ?? string.Empty, target);
            }
        }

        return map;
    }

    /// <summary>Resolves a relationship target against the "xl/" folder, entirely inside the archive. Never touches the file system.</summary>
    private static string ResolvePath(string target)
    {
        var segments = new List<string>();
        var combined = target.StartsWith('/') ? target[1..] : "xl/" + target;
        foreach (var segment in combined.Split('/'))
        {
            if (segment is "" or ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    throw new ReadFailure(Damaged);
                }

                segments.RemoveAt(segments.Count - 1);
            }
            else
            {
                segments.Add(segment);
            }
        }

        return string.Join('/', segments);
    }

    // ---- shared strings ----
    private static List<string> ReadSharedStrings(XmlReader reader)
    {
        var strings = new List<string>();
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "si")
            {
                using var item = reader.ReadSubtree();
                strings.Add(ReadRichText(item));
            }
        }

        return strings;
    }

    /// <summary>Joins every text run, skipping phonetic (furigana) runs.</summary>
    private static string ReadRichText(XmlReader reader)
    {
        var text = new StringBuilder();
        reader.Read();
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "t")
            {
                text.Append(reader.ReadElementContentAsString());
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "rPh")
            {
                reader.Skip();
            }
            else
            {
                reader.Read();
            }
        }

        return text.ToString();
    }

    // ---- styles: which cell formats are dates ----
    private static bool[] ReadStyles(XmlReader reader)
    {
        var customCodes = new Dictionary<int, string>();
        var isDate = new List<bool>();
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.LocalName == "numFmt")
            {
                if (int.TryParse(reader.GetAttribute("numFmtId"), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                {
                    customCodes[id] = reader.GetAttribute("formatCode") ?? string.Empty;
                }
            }
            else if (reader.LocalName == "cellXfs")
            {
                using var xfs = reader.ReadSubtree();
                while (xfs.Read())
                {
                    if (xfs.NodeType == XmlNodeType.Element && xfs.LocalName == "xf")
                    {
                        if (isDate.Count >= MaxStyles)
                        {
                            throw new ReadFailure(TooComplex);
                        }

                        var known = int.TryParse(xfs.GetAttribute("numFmtId"), NumberStyles.None, CultureInfo.InvariantCulture, out var formatId);
                        isDate.Add(known && IsDateFormat(formatId, customCodes));
                    }
                }
            }
        }

        return isDate.ToArray();
    }

    private static bool IsDateFormat(int id, Dictionary<int, string> customCodes)
    {
        if (customCodes.TryGetValue(id, out var code))
        {
            return IsDateCode(code);
        }

        return id is (>= 14 and <= 22) or (>= 27 and <= 36) or (>= 45 and <= 47) or (>= 50 and <= 58);
    }

    /// <summary>True when a custom number format shows a date or time. Text in quotes, escaped characters and colour or locale tags are ignored.</summary>
    internal static bool IsDateCode(string code)
    {
        for (var i = 0; i < code.Length; i++)
        {
            var c = code[i];
            switch (c)
            {
                case '"':
                    var close = code.IndexOf('"', i + 1);
                    i = close < 0 ? code.Length : close;
                    break;
                case '[':
                    var end = code.IndexOf(']', i + 1);
                    var tag = end < 0 ? code[(i + 1)..] : code[(i + 1)..end];
                    if (tag.Length > 0 && tag.All(t => char.ToLowerInvariant(t) is 'h' or 'm' or 's'))
                    {
                        return true;
                    }

                    i = end < 0 ? code.Length : end;
                    break;
                case '\\':
                case '_':
                case '*':
                    i++;
                    break;
                default:
                    if (char.ToLowerInvariant(c) is 'y' or 'm' or 'd' or 'h' or 's')
                    {
                        return true;
                    }

                    break;
            }
        }

        return false;
    }

    // ---- the sheet ----
    private sealed record SheetContext(List<string> Shared, bool[] DateStyles, bool Date1904, int MaxDataRows, int MaxTotalCells);

    private static List<SourceRow> ReadSheet(XmlReader reader, SheetContext context)
    {
        var rows = new List<SourceRow>();
        var lastRow = 0;
        var totalCells = 0;
        var seenHeader = false;
        var dataRows = 0;

        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "row")
            {
                continue;
            }

            var number = ParseRowNumber(reader.GetAttribute("r"), lastRow);
            lastRow = number;

            using var rowReader = reader.ReadSubtree();
            var cells = ReadRow(rowReader, context);
            totalCells += cells.Length;
            if (totalCells > context.MaxTotalCells)
            {
                throw new ReadFailure(TooComplex);
            }

            if (cells.Length == 0)
            {
                continue;
            }

            rows.Add(new SourceRow(number, cells));
            if (!seenHeader)
            {
                seenHeader = true;
            }
            else if (++dataRows > context.MaxDataRows)
            {
                // One row past the limit is enough for the caller to report "too many rows".
                break;
            }
        }

        return rows;
    }

    private static int ParseRowNumber(string? reference, int lastRow)
    {
        var number = lastRow + 1;
        if (reference is not null && !int.TryParse(reference, NumberStyles.None, CultureInfo.InvariantCulture, out number))
        {
            throw new ReadFailure(Damaged);
        }

        if (number <= lastRow || number > MaxRowNumber)
        {
            throw new ReadFailure(Damaged);
        }

        return number;
    }

    /// <summary>Cells of one row as text, up to the last non-empty cell. A row with no content gives an empty array.</summary>
    private static string[] ReadRow(XmlReader reader, SheetContext context)
    {
        var cells = new List<string>();
        var nextColumn = 0;
        var lastFilled = -1;

        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "c")
            {
                continue;
            }

            var column = ParseColumn(reader.GetAttribute("r"), nextColumn);
            nextColumn = column + 1;
            var type = reader.GetAttribute("t");
            var style = int.TryParse(reader.GetAttribute("s"), NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? s : 0;

            string? value = null;
            string? inline = null;
            using (var cell = reader.ReadSubtree())
            {
                cell.Read();
                while (!cell.EOF)
                {
                    if (cell.NodeType == XmlNodeType.Element && cell.LocalName == "v")
                    {
                        value = cell.ReadElementContentAsString();
                    }
                    else if (cell.NodeType == XmlNodeType.Element && cell.LocalName == "is")
                    {
                        using var rich = cell.ReadSubtree();
                        inline = ReadRichText(rich);
                        cell.Read();
                    }
                    else if (cell.NodeType == XmlNodeType.Element && cell.LocalName == "f")
                    {
                        cell.Skip();
                    }
                    else
                    {
                        cell.Read();
                    }
                }
            }

            var text = CellText(type, style, value, inline, context);
            if (text.Length == 0)
            {
                continue;
            }

            while (cells.Count <= column)
            {
                cells.Add(string.Empty);
            }

            cells[column] = text;
            lastFilled = Math.Max(lastFilled, column);
        }

        return lastFilled < 0 ? Array.Empty<string>() : cells.Take(lastFilled + 1).ToArray();
    }

    private static int ParseColumn(string? reference, int fallback)
    {
        if (string.IsNullOrEmpty(reference))
        {
            return CheckColumn(fallback);
        }

        var column = 0;
        var i = 0;
        for (; i < reference.Length && char.IsAsciiLetter(reference[i]); i++)
        {
            column = (column * 26) + (char.ToUpperInvariant(reference[i]) - 'A' + 1);
            if (column > MaxColumns + 1)
            {
                throw new ReadFailure(TooManyColumns);
            }
        }

        if (i == 0)
        {
            throw new ReadFailure(Damaged);
        }

        return CheckColumn(column - 1);
    }

    private static int CheckColumn(int column) => column is >= 0 and < MaxColumns ? column : throw new ReadFailure(TooManyColumns);

    private static string CellText(string? type, int style, string? value, string? inline, SheetContext context)
    {
        switch (type)
        {
            case "s":
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= context.Shared.Count)
                {
                    throw new ReadFailure(Damaged);
                }

                return context.Shared[index];
            case "inlineStr":
                return inline ?? value ?? string.Empty;
            case "b":
                return value == "1" ? "TRUE" : "FALSE";
            case "str":
            case "e":
            case "d":
                return value ?? string.Empty;
            default:
                return NumberText(value, style, context);
        }
    }

    private static string NumberText(string? value, int style, SheetContext context)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (style < context.DateStyles.Length && context.DateStyles[style]
            && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial)
            && serial >= 1 && serial < MaxDateSerial + 1)
        {
            return SerialToText(serial, context.Date1904);
        }

        // Excel stores doubles to 17 digits (1234567.89 is saved as 1234567.8899999999) but only keeps 15 significant
        // digits itself, so that is what the user sees and what is read here. Exponent forms (1E-2) are written out too.
        if (SignificantDigits(value) > 15 || value.Contains('E', StringComparison.Ordinal) || value.Contains('e', StringComparison.Ordinal))
        {
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
            {
                return value;
            }

            var rounded = number.ToString("G15", CultureInfo.InvariantCulture);
            return decimal.TryParse(rounded, NumberStyles.Float, CultureInfo.InvariantCulture, out var plain)
                ? plain.ToString(CultureInfo.InvariantCulture)
                : value;
        }

        return value;
    }

    private static int SignificantDigits(string value)
    {
        var count = 0;
        var started = false;
        foreach (var c in value)
        {
            if (c is 'E' or 'e')
            {
                break;
            }

            if (!char.IsAsciiDigit(c) || (c == '0' && !started))
            {
                continue;
            }

            started = true;
            count++;
        }

        return count;
    }

    private static string SerialToText(double serial, bool date1904)
    {
        var epoch = date1904 ? new DateTime(1904, 1, 1) : new DateTime(1899, 12, 30);
        var days = Math.Floor(serial);
        var seconds = (int)Math.Round((serial - days) * 86_400, MidpointRounding.AwayFromZero);
        if (seconds == 86_400)
        {
            days++;
            seconds = 0;
        }

        var when = epoch.AddDays(days).AddSeconds(seconds);
        return when.ToString(seconds == 0 ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private static bool IsTrue(string? value) => value is "1" or "true";
}
