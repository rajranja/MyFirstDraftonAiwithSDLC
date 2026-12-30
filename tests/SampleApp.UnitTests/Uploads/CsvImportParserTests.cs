using FluentAssertions;
using SampleApp.Core.Uploads;

namespace SampleApp.UnitTests.Uploads;

public class CsvImportParserTests
{
    private const string Header = "AccountId,TransactionDate,Amount,Currency,Category,Location,Channel,ExternalRef,Counterparty";
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private static readonly IReadOnlyDictionary<string, int> Categories =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Groceries"] = 1, ["Travel"] = 2 };

    private static ParsedImport Parse(string csv, int maxRows = 100) => CsvImportParser.Parse(csv, maxRows, Categories, Now);

    private static string Csv(params string[] lines) => string.Join("\n", lines) + "\n";

    private const string GoodRow = "ACC-1,2026-05-01T10:30:00Z,125.50,usd,groceries,US-NYC,online,REF-1,Corner Shop";

    // ---- AC-U1: valid file ----
    [Fact]
    public void Parse_ValidRow_MapsEveryField()
    {
        var result = Parse(Csv(Header, GoodRow));

        result.StructuralError.Should().BeNull();
        result.RowsTotal.Should().Be(1);
        result.Rejected.Should().BeEmpty();
        var row = result.Accepted.Should().ContainSingle().Subject;
        row.RowNumber.Should().Be(2);
        row.ExternalRef.Should().Be("REF-1");
        row.Transaction.AccountId.Should().Be("ACC-1");
        row.Transaction.AmountMinor.Should().Be(12_550);
        row.Transaction.Currency.Should().Be("USD");
        row.Transaction.CategoryId.Should().Be(1);
        row.Transaction.Channel.Should().Be("Online");
        row.Transaction.Location.Should().Be("US-NYC");
        row.Transaction.CounterpartyName.Should().Be("Corner Shop");
        row.Transaction.TransactionUtc.Should().Be(new DateTime(2026, 5, 1, 10, 30, 0, DateTimeKind.Utc));
        row.Transaction.TransactionUtc.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void Parse_HeaderIsCaseInsensitiveOrderIndependentAndExtraColumnsAreIgnored()
    {
        var csv = Csv("channel,LOCATION,category,Currency,amount,transactiondate,ACCOUNTID,Notes",
            "ATM,US-NYC,Travel,EUR,10.00,2026-05-01,ACC-9,ignored");

        var result = Parse(csv);

        var row = result.Accepted.Should().ContainSingle().Subject;
        row.Transaction.AccountId.Should().Be("ACC-9");
        row.Transaction.Channel.Should().Be("ATM");
        row.Transaction.CategoryId.Should().Be(2);
        row.ExternalRef.Should().BeNull();
        row.Transaction.CounterpartyName.Should().BeNull();
    }

    [Fact]
    public void Parse_QuotedFieldsWithCommasQuotesAndNewlines_AreReadCorrectly()
    {
        var csv = Header + "\r\n" +
                  "ACC-1,2026-05-01,10.00,USD,Groceries,\"US, NYC\",Online,,\"Bob \"\"The\"\" Shop\nSecond line\"\r\n";

        var result = Parse(csv);

        var row = result.Accepted.Should().ContainSingle().Subject;
        row.Transaction.Location.Should().Be("US, NYC");
        row.Transaction.CounterpartyName.Should().Be("Bob \"The\" Shop\nSecond line");
    }

    [Fact]
    public void Parse_LeadingByteOrderMarkAndBlankLines_AreHandledAndBlankRowsStillCountForRowNumbers()
    {
        var csv = "\uFEFF" + Csv(Header, "", GoodRow);

        var result = Parse(csv);

        result.RowsTotal.Should().Be(1);
        result.Accepted.Single().RowNumber.Should().Be(3);
    }

    [Theory]
    [InlineData("2026-05-01", "2026-05-01T00:00:00Z")]
    [InlineData("2026-05-01 10:30", "2026-05-01T10:30:00Z")]
    [InlineData("2026-05-01T10:30:15Z", "2026-05-01T10:30:15Z")]
    [InlineData("2026-05-01T10:30:00+02:00", "2026-05-01T08:30:00Z")]
    public void Parse_AcceptedDateFormats_AreConvertedToUtc(string input, string expectedUtc)
    {
        var result = Parse(Csv(Header, $"ACC-1,{input},10.00,USD,Groceries,US-NYC,Online,,"));

        result.Accepted.Single().Transaction.TransactionUtc
            .Should().Be(DateTime.Parse(expectedUtc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal));
    }

    [Fact]
    public void Parse_CellsStartingWithFormulaCharacters_AreKeptAsPlainText()
    {
        var result = Parse(Csv(Header, "ACC-1,2026-05-01,10.00,USD,Groceries,US-NYC,Online,@REF,=HYPERLINK(\"http://x\")"));

        var row = result.Accepted.Should().ContainSingle().Subject;
        row.ExternalRef.Should().Be("@REF");
        row.Transaction.CounterpartyName.Should().Be("=HYPERLINK(\"http://x\")");
    }

    // ---- AC-U2: structural errors reject the whole file ----
    [Fact]
    public void Parse_EmptyText_IsStructural()
    {
        Parse("").StructuralError.Should().Contain("empty");
        Parse("\n\n").StructuralError.Should().Contain("empty");
    }

    [Fact]
    public void Parse_HeaderOnly_IsStructural()
    {
        Parse(Csv(Header)).StructuralError.Should().Contain("no data rows");
    }

    [Fact]
    public void Parse_MissingRequiredColumns_NamesThemAndRejectsTheFile()
    {
        var result = Parse(Csv("AccountId,Amount,Currency", "ACC-1,1.00,USD"));

        result.StructuralError.Should().Contain("TransactionDate").And.Contain("Category").And.Contain("Location").And.Contain("Channel");
        result.StructuralError.Should().NotContain("AccountId,");
        result.Accepted.Should().BeEmpty();
    }

    [Fact]
    public void Parse_DuplicateColumn_IsStructural()
    {
        var result = Parse(Csv(Header + ",amount", GoodRow + ",5"));

        result.StructuralError.Should().Contain("more than once").And.Contain("amount");
    }

    [Fact]
    public void Parse_UnterminatedQuote_IsStructural()
    {
        var result = Parse(Csv(Header, "ACC-1,2026-05-01,10.00,USD,Groceries,\"US-NYC,Online,,"));

        result.StructuralError.Should().Contain("quote");
    }

    [Fact]
    public void Parse_MoreRowsThanTheLimit_IsStructuralAndNamesTheLimit()
    {
        var result = Parse(Csv(Header, GoodRow, GoodRow.Replace("REF-1", "REF-2"), GoodRow.Replace("REF-1", "REF-3")), maxRows: 2);

        result.StructuralError.Should().Contain("more than 2 rows");
        result.Accepted.Should().BeEmpty();
    }

    [Fact]
    public void Parse_ExactlyTheRowLimit_IsAllowed()
    {
        var result = Parse(Csv(Header, GoodRow, GoodRow.Replace("REF-1", "REF-2")), maxRows: 2);

        result.StructuralError.Should().BeNull();
        result.Accepted.Should().HaveCount(2);
    }

    // ---- AC-U2: row-level errors ----
    [Fact]
    public void Parse_BadRowsAreRejectedWithRowNumberAndReasonWhileGoodRowsStillImport()
    {
        var csv = Csv(Header,
            GoodRow,
            "ACC-2,2026-05-01,-5,USD,Groceries,US-NYC,Online,REF-2,",
            GoodRow.Replace("REF-1", "REF-3"));

        var result = Parse(csv);

        result.RowsTotal.Should().Be(3);
        result.Accepted.Select(r => r.RowNumber).Should().Equal(2, 4);
        var error = result.Rejected.Should().ContainSingle().Subject;
        error.RowNumber.Should().Be(3);
        error.Message.Should().Contain("Amount must be greater than zero");
    }

    [Theory]
    [InlineData(",2026-05-01,10.00,USD,Groceries,US-NYC,Online", "AccountId is required")]
    [InlineData("ACC-1,,10.00,USD,Groceries,US-NYC,Online", "TransactionDate is required")]
    [InlineData("ACC-1,yesterday,10.00,USD,Groceries,US-NYC,Online", "TransactionDate is not a valid date")]
    [InlineData("ACC-1,2026-06-02,10.00,USD,Groceries,US-NYC,Online", "TransactionDate cannot be in the future")]
    [InlineData("ACC-1,2026-05-01,,USD,Groceries,US-NYC,Online", "Amount is required")]
    [InlineData("ACC-1,2026-05-01,abc,USD,Groceries,US-NYC,Online", "Amount is not a valid number")]
    [InlineData("ACC-1,2026-05-01,0,USD,Groceries,US-NYC,Online", "Amount must be greater than zero")]
    [InlineData("ACC-1,2026-05-01,1.005,USD,Groceries,US-NYC,Online", "Amount can have at most two decimal places")]
    [InlineData("ACC-1,2026-05-01,99999999999999999,USD,Groceries,US-NYC,Online", "Amount is too large")]
    [InlineData("ACC-1,2026-05-01,10,US,Groceries,US-NYC,Online", "Currency must be a three-letter code")]
    [InlineData("ACC-1,2026-05-01,10,USD,,US-NYC,Online", "Category is required")]
    [InlineData("ACC-1,2026-05-01,10,USD,Gadgets,US-NYC,Online", "Category 'Gadgets' does not exist or is inactive")]
    [InlineData("ACC-1,2026-05-01,10,USD,Groceries,,Online", "Location is required")]
    [InlineData("ACC-1,2026-05-01,10,USD,Groceries,US-NYC,", "Channel is required")]
    [InlineData("ACC-1,2026-05-01,10,USD,Groceries,US-NYC,Carrier pigeon", "Channel must be one of")]
    public void Parse_InvalidField_IsRejectedWithAClearReason(string row, string expectedMessage)
    {
        var csv = Csv("AccountId,TransactionDate,Amount,Currency,Category,Location,Channel", row);

        var result = Parse(csv);

        result.Accepted.Should().BeEmpty();
        result.Rejected.Should().ContainSingle().Which.Message.Should().Contain(expectedMessage);
    }

    [Theory]
    [InlineData("AccountId", 51)]
    [InlineData("Location", 101)]
    [InlineData("Counterparty", 201)]
    [InlineData("ExternalRef", 101)]
    public void Parse_TooLongText_IsRejected(string column, int length)
    {
        var cells = new Dictionary<string, string>
        {
            ["AccountId"] = "ACC-1",
            ["TransactionDate"] = "2026-05-01",
            ["Amount"] = "10",
            ["Currency"] = "USD",
            ["Category"] = "Groceries",
            ["Location"] = "US-NYC",
            ["Channel"] = "Online",
            ["ExternalRef"] = "",
            ["Counterparty"] = "",
        };
        cells[column] = new string('x', length);
        var csv = Csv(Header, string.Join(',', Header.Split(',').Select(h => cells[h])));

        var result = Parse(csv);

        result.Rejected.Should().ContainSingle().Which.Message.Should().Contain(column).And.Contain("too long");
    }

    [Fact]
    public void Parse_RowWithSeveralProblems_ListsAllOfThem()
    {
        var result = Parse(Csv(Header, "ACC-1,nope,0,US,Gadgets,US-NYC,Online,,"));

        var message = result.Rejected.Should().ContainSingle().Subject.Message;
        message.Should().Contain("TransactionDate").And.Contain("Amount").And.Contain("Currency").And.Contain("Category");
    }

    [Fact]
    public void Parse_RowWithFewerCellsThanTheHeader_IsRejected()
    {
        var result = Parse(Csv(Header, "ACC-1,2026-05-01,10.00"));

        result.Rejected.Should().ContainSingle().Which.Message.Should().Contain("3 columns").And.Contain("expected");
    }

    [Fact]
    public void Parse_DuplicateExternalRefInTheFile_RejectsTheLaterRow()
    {
        var result = Parse(Csv(Header, GoodRow, GoodRow.Replace("ACC-1", "ACC-2")));

        result.Accepted.Should().ContainSingle().Which.RowNumber.Should().Be(2);
        var error = result.Rejected.Should().ContainSingle().Subject;
        error.RowNumber.Should().Be(3);
        error.Message.Should().Contain("ExternalRef 'REF-1' appears earlier in this file");
    }

    [Fact]
    public void Parse_ExternalRefComparisonIgnoresCase()
    {
        var result = Parse(Csv(Header, GoodRow, GoodRow.Replace("REF-1", "ref-1")));

        result.Rejected.Should().ContainSingle();
    }

    [Fact]
    public void Parse_AmountWithThousandsSeparatorInQuotes_IsAccepted()
    {
        var result = Parse(Csv(Header, "ACC-1,2026-05-01,\"1,234.56\",USD,Groceries,US-NYC,Online,,"));

        result.Accepted.Single().Transaction.AmountMinor.Should().Be(123_456);
    }

    // ---- AC-U3: rows that carry their own (sheet) row numbers ----
    private static SourceRow Src(int number, string line) => new(number, line.Split(','));

    [Fact]
    public void ParseRows_RowsWithGaps_ReportErrorsAtTheirOwnRowNumbers()
    {
        var rows = new[]
        {
            Src(1, Header),
            Src(4, GoodRow),
            Src(6, "ACC-2,2026-05-01,0,USD,Groceries,US-NYC,Online,,Shop"),
            Src(9, "ACC-3,2026-05-01,5.00,USD,Nope,US-NYC,Online,,Shop"),
        };

        var result = CsvImportParser.ParseRows(rows, 100, Categories, Now);

        result.StructuralError.Should().BeNull();
        result.RowsTotal.Should().Be(3);
        result.Accepted.Select(r => r.RowNumber).Should().Equal(4);
        result.Rejected.Select(r => r.RowNumber).Should().Equal(6, 9);
    }

    [Fact]
    public void ParseRows_HeaderNotOnTheFirstSheetRow_IsStillTheHeader()
    {
        var result = CsvImportParser.ParseRows(new[] { Src(3, Header), Src(4, GoodRow) }, 100, Categories, Now);

        result.StructuralError.Should().BeNull();
        result.Accepted.Should().ContainSingle().Which.RowNumber.Should().Be(4);
    }
}
