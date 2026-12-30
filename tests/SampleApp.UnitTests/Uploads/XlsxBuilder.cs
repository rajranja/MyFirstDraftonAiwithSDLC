using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace SampleApp.UnitTests.Uploads;

/// <summary>A cell value with an explicit style index (see <see cref="XlsxBuilder"/> for what each index means).</summary>
internal sealed record XlsxCell(object? Value, int Style = 0);

/// <summary>
/// Builds small, valid .xlsx files for tests. Style indexes: 0 General, 1 built-in date (14), 2 custom "yyyy-mm-dd hh:mm",
/// 3 custom "#,##0.00", 4 custom 0.00 "days" (letters inside quotes are text, not a date), 5 built-in date-time (22).
/// Values: string, int, long, double, decimal, DateTime (a date-styled number), bool, null (empty cell), or <see cref="XlsxCell"/>.
/// </summary>
internal sealed class XlsxBuilder
{
    private sealed record SheetData(string Name, bool Hidden, List<(int? Row, object?[] Cells)> Rows);

    private readonly List<SheetData> _sheets = new();
    private SheetData _current;

    public XlsxBuilder()
    {
        _current = new SheetData("Sheet1", false, new());
        _sheets.Add(_current);
    }

    public bool InlineStrings { get; set; }

    public bool Date1904 { get; set; }

    public bool AbsoluteSheetTargets { get; set; }

    public bool OmitCellReferences { get; set; }

    public XlsxBuilder Row(params object?[] cells)
    {
        _current.Rows.Add((null, cells));
        return this;
    }

    public XlsxBuilder RowAt(int number, params object?[] cells)
    {
        _current.Rows.Add((number, cells));
        return this;
    }

    public XlsxBuilder NextSheet(string name, bool hidden = false)
    {
        _current = new SheetData(name, hidden, new());
        _sheets.Add(_current);
        return this;
    }

    public XlsxBuilder HideFirstSheet()
    {
        _sheets[0] = _sheets[0] with { Hidden = true };
        return this;
    }

    public byte[] Build(Action<Dictionary<string, byte[]>>? tamper = null)
    {
        var shared = new List<string>();
        var sharedIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var sheetXml = _sheets.Select(s => SheetXml(s, shared, sharedIndex)).ToList();

        var zip = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        {
            Add(zip, "[Content_Types].xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="xml" ContentType="application/xml"/></Types>""");
            Add(zip, "_rels/.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");

            var sheets = new StringBuilder();
            var rels = new StringBuilder();
            for (var i = 0; i < _sheets.Count; i++)
            {
                var state = _sheets[i].Hidden ? " state=\"hidden\"" : string.Empty;
                sheets.Append(CultureInfo.InvariantCulture, $"<sheet name=\"{SecurityElement.Escape(_sheets[i].Name)}\" sheetId=\"{i + 1}\"{state} r:id=\"rId{i + 1}\"/>");
                var target = AbsoluteSheetTargets ? $"/xl/worksheets/sheet{i + 1}.xml" : $"worksheets/sheet{i + 1}.xml";
                rels.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"{target}\"/>");
            }

            var date1904 = Date1904 ? "<workbookPr date1904=\"1\"/>" : "<workbookPr/>";
            Add(zip, "xl/workbook.xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">{date1904}<sheets>{sheets}</sheets></workbook>""");
            Add(zip, "xl/_rels/workbook.xml.rels", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{rels}</Relationships>""");
            Add(zip, "xl/styles.xml", StylesXml);
            if (!InlineStrings)
            {
                var strings = string.Concat(shared.Select(s => $"<si><t xml:space=\"preserve\">{SecurityElement.Escape(s)}</t></si>"));
                Add(zip, "xl/sharedStrings.xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="{shared.Count}" uniqueCount="{shared.Count}">{strings}</sst>""");
            }

            for (var i = 0; i < sheetXml.Count; i++)
            {
                Add(zip, $"xl/worksheets/sheet{i + 1}.xml", sheetXml[i]);
            }

        }

        tamper?.Invoke(zip);
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in zip)
            {
                using var stream = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
                stream.Write(bytes);
            }
        }

        return memory.ToArray();
    }

    private const string StylesXml = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
        <numFmts count="3"><numFmt numFmtId="164" formatCode="yyyy\-mm\-dd\ hh:mm"/><numFmt numFmtId="165" formatCode="#,##0.00"/><numFmt numFmtId="166" formatCode="0.00&quot; days&quot;"/></numFmts>
        <cellXfs count="6"><xf numFmtId="0"/><xf numFmtId="14"/><xf numFmtId="164"/><xf numFmtId="165"/><xf numFmtId="166"/><xf numFmtId="22"/></cellXfs>
        </styleSheet>
        """;

    private static void Add(Dictionary<string, byte[]> zip, string name, string content) =>
        zip[name] = new UTF8Encoding(false).GetBytes(content);

    private string SheetXml(SheetData sheet, List<string> shared, Dictionary<string, int> sharedIndex)
    {
        var xml = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");
        var autoRow = 0;
        foreach (var (rowNumber, cells) in sheet.Rows)
        {
            var number = rowNumber ?? ++autoRow;
            autoRow = number;
            xml.Append(CultureInfo.InvariantCulture, $"<row r=\"{number}\">");
            for (var c = 0; c < cells.Length; c++)
            {
                var cell = cells[c] as XlsxCell ?? new XlsxCell(cells[c]);
                if (cell.Value is null)
                {
                    continue;
                }

                var reference = OmitCellReferences ? string.Empty : $" r=\"{Column(c)}{number}\"";
                xml.Append(CellXml(cell, reference, shared, sharedIndex));
            }

            xml.Append("</row>");
        }

        xml.Append("</sheetData></worksheet>");
        return xml.ToString();
    }

    private string CellXml(XlsxCell cell, string reference, List<string> shared, Dictionary<string, int> sharedIndex)
    {
        var style = cell.Style;
        switch (cell.Value)
        {
            case string text when InlineStrings:
                return $"<c{reference} t=\"inlineStr\"><is><t xml:space=\"preserve\">{SecurityElement.Escape(text)}</t></is></c>";
            case string text:
                if (!sharedIndex.TryGetValue(text, out var index))
                {
                    index = shared.Count;
                    shared.Add(text);
                    sharedIndex[text] = index;
                }

                return $"<c{reference} t=\"s\"><v>{index}</v></c>";
            case bool flag:
                return $"<c{reference} t=\"b\"><v>{(flag ? 1 : 0)}</v></c>";
            case DateTime date:
                if (style == 0)
                {
                    style = date.TimeOfDay == TimeSpan.Zero ? 1 : 5;
                }

                return $"<c{reference} s=\"{style}\"><v>{Serial(date).ToString("R", CultureInfo.InvariantCulture)}</v></c>";
            case RawNumber raw:
                return $"<c{reference} s=\"{style}\"><v>{raw.Text}</v></c>";
            case RawXml xml:
                return xml.Text.Replace("{r}", reference, StringComparison.Ordinal);
            default:
                var number = Convert.ToString(cell.Value, CultureInfo.InvariantCulture) ?? string.Empty;
                if (cell.Value is double d)
                {
                    number = d.ToString("R", CultureInfo.InvariantCulture);
                }

                return $"<c{reference} s=\"{style}\"><v>{number}</v></c>";
        }
    }

    private double Serial(DateTime date)
    {
        var epoch = Date1904 ? new DateTime(1904, 1, 1) : new DateTime(1899, 12, 30);
        return (date - epoch).TotalDays;
    }

    private static string Column(int index)
    {
        var name = string.Empty;
        for (var n = index + 1; n > 0; n = (n - 1) / 26)
        {
            name = (char)('A' + ((n - 1) % 26)) + name;
        }

        return name;
    }

    /// <summary>A numeric cell whose text is written exactly as given (for example "1E-2").</summary>
    public sealed record RawNumber(string Text);

    /// <summary>A complete &lt;c&gt; element; "{r}" is replaced by the cell reference attribute.</summary>
    public sealed record RawXml(string Text);
}
