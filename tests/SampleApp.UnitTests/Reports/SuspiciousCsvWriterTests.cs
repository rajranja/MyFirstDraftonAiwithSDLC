using FluentAssertions;
using SampleApp.Core.Domain;
using SampleApp.Core.Reports;

namespace SampleApp.UnitTests.Reports;

public sealed class SuspiciousCsvWriterTests
{
    private static SuspiciousRow Row(string account = "ACC-1", string? counterparty = "Shop", string rules = "LARGE_AMOUNT", string location = "US") =>
        new(7, new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc), account, counterparty, "Groceries", 123456, "USD", location, "Online", 65, RiskLevel.High, InvestigationStatus.InReview, rules);

    private static string[] Lines(string csv) => csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Write_NoRows_HasOnlyTheHeader()
    {
        var lines = Lines(SuspiciousCsvWriter.Write([]));

        lines.Should().ContainSingle().Which.Should().Be("TransactionId,DateUtc,AccountId,Counterparty,Category,Amount,Currency,Location,Channel,RiskScore,RiskLevel,Status,Rules");
    }

    [Fact]
    public void Write_OneRow_WritesEveryColumnInOrder()
    {
        var lines = Lines(SuspiciousCsvWriter.Write([Row()]));

        lines[1].Should().Be("7,2026-03-04 05:06:07,ACC-1,Shop,Groceries,1234.56,USD,US,Online,65,High,InReview,LARGE_AMOUNT");
    }

    [Theory]
    [InlineData("=SUM(A1:A9)")]
    [InlineData("+1+1")]
    [InlineData("-2+3")]
    [InlineData("@cmd")]
    public void Write_FormulaLeadingText_GetsALeadingApostrophe(string dangerous)
    {
        var lines = Lines(SuspiciousCsvWriter.Write([Row(counterparty: dangerous, location: dangerous, account: dangerous, rules: dangerous)]));

        lines[1].Should().Contain("'" + dangerous);
        lines[1].Split(',').Where(c => c.Contains(dangerous, StringComparison.Ordinal)).Should().OnlyContain(c => c.StartsWith('\''));
    }

    [Theory]
    [InlineData("\tTAB")]
    [InlineData("\rCR")]
    public void Neutralise_TabOrCarriageReturnLead_GetsAnApostrophe(string value)
    {
        SuspiciousCsvWriter.Neutralise(value).Should().Be("'" + value);
    }

    [Fact]
    public void Neutralise_SafeOrEmptyText_IsUnchanged()
    {
        SuspiciousCsvWriter.Neutralise("Shop = good").Should().Be("Shop = good");
        SuspiciousCsvWriter.Neutralise("").Should().Be("");
        SuspiciousCsvWriter.Neutralise(null).Should().Be("");
    }

    [Fact]
    public void Write_CommaQuoteAndNewline_AreQuotedPerRfc4180()
    {
        var csv = SuspiciousCsvWriter.Write([Row(counterparty: "Smith, \"Bob\"\nJr")]);

        csv.Should().Contain("\"Smith, \"\"Bob\"\"\nJr\"");
    }

    [Fact]
    public void Write_FormulaThatAlsoNeedsQuoting_IsNeutralisedThenQuoted()
    {
        var csv = SuspiciousCsvWriter.Write([Row(counterparty: "=A1,B1")]);

        csv.Should().Contain("\"'=A1,B1\"");
    }

    [Fact]
    public void Write_AmountIsPlainNumberWithTwoDecimalsAndNoThousandsSeparator()
    {
        var csv = SuspiciousCsvWriter.Write([Row() with { AmountMinor = 100_000_000_005 }]);

        csv.Should().Contain(",1000000000.05,");
    }

    [Fact]
    public void Write_RowsEndWithCrLf()
    {
        SuspiciousCsvWriter.Write([Row()]).Should().EndWith("\r\n");
    }
}
