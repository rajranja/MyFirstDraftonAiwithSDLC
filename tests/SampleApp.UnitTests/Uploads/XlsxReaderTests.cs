using System.IO.Compression;
using System.Text;
using FluentAssertions;
using SampleApp.Core.Uploads;

namespace SampleApp.UnitTests.Uploads;

public sealed class XlsxReaderTests
{
    private const int Plenty = 1000;

    private static XlsxReadResult Read(XlsxBuilder builder, int maxRows = Plenty, XlsxLimits? limits = null, Action<Dictionary<string, byte[]>>? tamper = null) =>
        XlsxReader.Read(builder.Build(tamper), maxRows, limits);

    private static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    private static string[][] Cells(XlsxReadResult result) => result.Rows.Select(r => r.Cells).ToArray();

    // ---- text ----
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Read_TextCells_AreReadFromSharedOrInlineStrings(bool inline)
    {
        var result = Read(new XlsxBuilder { InlineStrings = inline }.Row("AccountId", "Location").Row("ACC-1", "US"));

        result.Error.Should().BeNull();
        Cells(result).Should().BeEquivalentTo(new[] { new[] { "AccountId", "Location" }, new[] { "ACC-1", "US" } }, o => o.WithStrictOrdering());
        result.Rows.Select(r => r.Number).Should().Equal(1, 2);
    }

    [Fact]
    public void Read_TextWithMarkupAndPreservedSpaces_IsReadVerbatim()
    {
        var result = Read(new XlsxBuilder().Row("  <b>Tom & Jerry</b>  ", "=SUM(A1)"));

        Cells(result)[0].Should().Equal("  <b>Tom & Jerry</b>  ", "=SUM(A1)");
    }

    [Fact]
    public void Read_RichTextAndPhoneticRuns_AreJoinedWithoutPhoneticText()
    {
        var data = new XlsxBuilder().Row("x").Build(zip =>
        {
            zip["xl/sharedStrings.xml"] = Utf8("""<?xml version="1.0"?><sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><si><r><t>Hel</t></r><r><rPr><b/></rPr><t>lo</t></r><rPh sb="0" eb="1"><t>IGNORED</t></rPh></si></sst>""");
        });

        var result = XlsxReader.Read(data, Plenty);

        Cells(result)[0].Should().Equal("Hello");
    }

    [Fact]
    public void Read_FormulaStringResultAndErrorAndBoolean_AreReadAsText()
    {
        var builder = new XlsxBuilder().Row(
            new XlsxBuilder.RawXml("<c{r} t=\"str\"><f>A1&amp;B1</f><v>joined</v></c>"),
            new XlsxBuilder.RawXml("<c{r} t=\"e\"><v>#DIV/0!</v></c>"),
            true,
            false);

        Cells(Read(builder))[0].Should().Equal("joined", "#DIV/0!", "TRUE", "FALSE");
    }

    [Fact]
    public void Read_IsoDateTypedCell_KeepsTheIsoText()
    {
        var builder = new XlsxBuilder().Row(new XlsxBuilder.RawXml("<c{r} t=\"d\"><v>2026-03-04T05:06:07Z</v></c>"));

        Cells(Read(builder))[0].Should().Equal("2026-03-04T05:06:07Z");
    }

    // ---- numbers ----
    [Theory]
    [InlineData("1234567.8899999999", "1234567.89")]
    [InlineData("0.30000000000000004", "0.3")]
    [InlineData("-19.989999999999998", "-19.99")]
    [InlineData("100.00000000000001", "100")]
    [InlineData("0.1", "0.1")]
    [InlineData("123456789012345", "123456789012345")]
    public void Read_ExcelSeventeenDigitDoubles_AreRoundedToTheFifteenDigitsExcelKeeps(string raw, string expected)
    {
        Cells(Read(new XlsxBuilder().Row(new XlsxBuilder.RawNumber(raw))))[0].Should().Equal(expected);
    }

    [Fact]
    public void Read_Numbers_KeepTheirExactText()
    {
        var result = Read(new XlsxBuilder().Row(12.5, 100, 0.1, 1234567.89m, -3));

        Cells(result)[0].Should().Equal("12.5", "100", "0.1", "1234567.89", "-3");
    }

    [Theory]
    [InlineData("1E-2", "0.01")]
    [InlineData("1.5E+3", "1500")]
    [InlineData("2.5e1", "25")]
    public void Read_ScientificNotation_IsWrittenOutAsPlainDecimal(string raw, string expected)
    {
        var result = Read(new XlsxBuilder().Row(new XlsxBuilder.RawNumber(raw)));

        Cells(result)[0].Should().Equal(expected);
    }

    [Fact]
    public void Read_NumberWithNonDateFormat_IsNotTurnedIntoADate()
    {
        var builder = new XlsxBuilder().Row(new XlsxCell(45000, 3), new XlsxCell(45000, 4), new XlsxCell(45000, 0));

        Cells(Read(builder))[0].Should().Equal("45000", "45000", "45000");
    }

    // ---- dates ----
    [Fact]
    public void Read_DateStyledCells_BecomeIsoDatesWithTimeOnlyWhenPresent()
    {
        var builder = new XlsxBuilder().Row(
            new DateTime(2026, 3, 4),
            new DateTime(2026, 3, 4, 5, 6, 7),
            new XlsxCell(new DateTime(2026, 12, 31, 23, 59, 0), 2));

        Cells(Read(builder))[0].Should().Equal("2026-03-04", "2026-03-04 05:06:07", "2026-12-31 23:59:00");
    }

    [Fact]
    public void Read_Workbook1904DateSystem_GivesTheSameDates()
    {
        var builder = new XlsxBuilder { Date1904 = true }.Row(new DateTime(2026, 3, 4, 12, 0, 0));

        Cells(Read(builder))[0].Should().Equal("2026-03-04 12:00:00");
    }

    [Fact]
    public void Read_OutOfRangeDateSerial_IsLeftAsANumberForTheRowCheckToReject()
    {
        var builder = new XlsxBuilder().Row(new XlsxCell(99999999, 1), new XlsxCell(-5, 1), new XlsxCell(0.5, 1));

        Cells(Read(builder))[0].Should().Equal("99999999", "-5", "0.5");
    }

    // ---- layout ----
    [Fact]
    public void Read_GapsBetweenRows_KeepTheRealRowNumbers_AndBlankRowsAreLeftOut()
    {
        var builder = new XlsxBuilder().RowAt(1, "H").RowAt(4, "a").RowAt(6, "b").RowAt(9, (object?)null, null);

        var result = Read(builder);

        result.Rows.Select(r => r.Number).Should().Equal(1, 4, 6);
    }

    [Fact]
    public void Read_SparseColumns_AreFilledWithEmptyText()
    {
        var builder = new XlsxBuilder().Row("a", null, null, "d", null);

        Cells(Read(builder))[0].Should().Equal("a", "", "", "d");
    }

    [Fact]
    public void Read_CellsWithoutReferences_AreReadInOrder()
    {
        var builder = new XlsxBuilder { OmitCellReferences = true }.Row("a", "b", "c");

        Cells(Read(builder))[0].Should().Equal("a", "b", "c");
    }

    [Fact]
    public void Read_AbsoluteSheetTarget_IsResolved()
    {
        var builder = new XlsxBuilder { AbsoluteSheetTargets = true }.Row("ok");

        Cells(Read(builder))[0].Should().Equal("ok");
    }

    [Fact]
    public void Read_OnlyTheFirstVisibleSheetIsRead()
    {
        var builder = new XlsxBuilder().Row("first").NextSheet("Other").Row("second");

        Cells(Read(builder)).Should().ContainSingle().Which.Should().Equal("first");
    }

    [Fact]
    public void Read_HiddenFirstSheet_IsSkipped()
    {
        var builder = new XlsxBuilder().Row("hidden").NextSheet("Shown").Row("shown").HideFirstSheet();

        Cells(Read(builder)).Should().ContainSingle().Which.Should().Equal("shown");
    }

    [Fact]
    public void Read_NoVisibleSheet_IsAnError()
    {
        var result = Read(new XlsxBuilder().Row("x").HideFirstSheet());

        result.Error.Should().Be("The workbook has no visible sheet.");
    }

    [Fact]
    public void Read_EmptySheet_GivesNoRowsAndNoError()
    {
        var result = Read(new XlsxBuilder());

        result.Error.Should().BeNull();
        result.Rows.Should().BeEmpty();
    }

    [Fact]
    public void Read_MoreDataRowsThanTheLimit_StopsOneRowAfterTheLimit()
    {
        var builder = new XlsxBuilder().Row("H");
        for (var i = 0; i < 50; i++)
        {
            builder.Row($"r{i}");
        }

        var result = Read(builder, maxRows: 3);

        result.Rows.Should().HaveCount(1 + 3 + 1);
    }

    // ---- bad files ----
    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 1, 2, 3, 4, 5 })]
    [InlineData(new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x00, 0x00 })]
    public void Read_NotAZipArchive_IsAnError(byte[] data)
    {
        XlsxReader.Read(data, Plenty).Error.Should().Be("The file is not a valid Excel (.xlsx) workbook.");
    }

    [Fact]
    public void Read_ZipWithoutAWorkbook_IsAnError()
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("hello.txt").Open());
            writer.Write("hi");
        }

        XlsxReader.Read(memory.ToArray(), Plenty).Error.Should().Be("The file is not a valid Excel (.xlsx) workbook.");
    }

    [Fact]
    public void Read_BrokenSheetXml_IsAnErrorThatDoesNotEchoContent()
    {
        var data = new XlsxBuilder().Row("x").Build(zip =>
        {
            zip["xl/worksheets/sheet1.xml"] = Utf8("<worksheet><sheetData><row r=\"1\"><c r=\"A1\"><v>SECRET-MARKER</v></c></row></sheetData>");
        });

        var result = XlsxReader.Read(data, Plenty);

        result.Error.Should().Be("The workbook could not be read. It may be damaged.");
        result.Error.Should().NotContain("SECRET-MARKER");
    }

    [Fact]
    public void Read_SharedStringIndexOutOfRange_IsAnError()
    {
        var builder = new XlsxBuilder().Row(new XlsxBuilder.RawXml("<c{r} t=\"s\"><v>99</v></c>"));

        Read(builder).Error.Should().Be("The workbook could not be read. It may be damaged.");
    }

    [Fact]
    public void Read_ColumnBeyondTheExcelLimit_IsAnError()
    {
        var builder = new XlsxBuilder().Row(new XlsxBuilder.RawXml("<c r=\"XFE1\" t=\"inlineStr\"><is><t>x</t></is></c>"));

        Read(builder).Error.Should().Be("The sheet has more columns than Excel allows. The file may be damaged.");
    }

    [Fact]
    public void Read_DoctypeInTheSheet_IsRefusedAndNeverExpanded()
    {
        var data = new XlsxBuilder().Row("x").Build(zip =>
        {
            zip["xl/worksheets/sheet1.xml"] = Utf8("""<?xml version="1.0"?><!DOCTYPE x [<!ENTITY boom "BOOM-EXPANDED">]><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>&boom;</t></is></c></row></sheetData></worksheet>""");
        });

        var result = XlsxReader.Read(data, Plenty);

        result.Error.Should().Be("The workbook could not be read. It may be damaged.");
        result.Rows.Should().BeEmpty();
    }

    [Fact]
    public void Read_DoctypeInSharedStrings_IsRefused()
    {
        var data = new XlsxBuilder().Row("x").Build(zip =>
        {
            zip["xl/sharedStrings.xml"] = Utf8("""<?xml version="1.0"?><!DOCTYPE sst [<!ENTITY a "aaaaaaaaaa"><!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;">]><sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><si><t>&b;</t></si></sst>""");
        });

        XlsxReader.Read(data, Plenty).Error.Should().Be("The workbook could not be read. It may be damaged.");
    }

    [Fact]
    public void Read_TooManyEntriesInTheArchive_IsAnError()
    {
        var limits = new XlsxLimits(MaxEntries: 5);

        var result = Read(new XlsxBuilder().Row("x"), limits: limits);

        result.Error.Should().Be("The workbook is too complex to read.");
    }

    [Fact]
    public void Read_SheetThatUnpacksBeyondTheLimit_IsAnErrorEvenIfItsHeaderLies()
    {
        var limits = new XlsxLimits(MaxSheetBytes: 10_000);
        var head = Encoding.UTF8.GetBytes("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>""");
        var data = new XlsxBuilder().Row("x").Build(zip =>
        {
            zip["xl/worksheets/sheet1.xml"] = head.Concat(Enumerable.Repeat((byte)'a', 800_000)).ToArray();
        });

        var result = XlsxReader.Read(data, Plenty, limits);

        result.Error.Should().Be("The workbook is too large once unpacked.");
    }

    [Fact]
    public void Read_SharedStringsThatUnpackBeyondTheLimit_IsAnError()
    {
        var limits = new XlsxLimits(MaxSharedStringBytes: 1_000);
        var builder = new XlsxBuilder().Row(new string('z', 5_000));

        Read(builder, limits: limits).Error.Should().Be("The workbook is too large once unpacked.");
    }

    [Fact]
    public void Read_ErrorMessages_NeverContainFileContent()
    {
        var data = new XlsxBuilder().Row("TOP-SECRET").Build(zip => zip.Remove("xl/workbook.xml"));

        var result = XlsxReader.Read(data, Plenty);

        result.Error.Should().NotBeNull().And.NotContain("TOP-SECRET");
    }
}
