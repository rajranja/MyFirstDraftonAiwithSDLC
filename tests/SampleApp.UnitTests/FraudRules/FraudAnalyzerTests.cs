using FluentAssertions;
using SampleApp.Core.Domain;
using SampleApp.Core.FraudRules;

namespace SampleApp.UnitTests.FraudRules;

public sealed class FraudAnalyzerTests
{
    private static readonly DateTime Now = new(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);
    private static readonly RiskThresholds Thresholds = new(MediumAtOrAbove: 30, HighAtOrAbove: 60);

    private static TransactionInput Tx(long amount = 5_000_00, string counterparty = "Acme", string location = "US-NY",
        DateTime? at = null, string account = "ACC-1") =>
        new(account, counterparty, amount, at ?? Now, location, "Online");

    private static RuleDefinition Large(bool enabled = true, int weight = 40, long threshold = 10_000_00) =>
        new("LARGE", FraudRuleType.LargeAmount, enabled, weight, $$"""{"thresholdMinor":{{threshold}}}""");

    private static RuleDefinition Repeated(bool enabled = true, int weight = 25, int count = 3, int minutes = 10) =>
        new("REPEAT", FraudRuleType.RepeatedTransaction, enabled, weight, $$"""{"minCount":{{count}},"windowMinutes":{{minutes}}}""");

    private static RuleDefinition Pattern(bool enabled = true, int weight = 30) =>
        new("PATTERN", FraudRuleType.SuspiciousPattern, enabled, weight,
            """{"thresholdMinor":1000000,"lowerPercent":90,"minCount":3,"windowHours":24}""");

    private static RuleDefinition Location(bool enabled = true, int weight = 20, string highRisk = "XX-HIGH") =>
        new("LOC", FraudRuleType.UnusualLocation, enabled, weight, $$"""{"highRiskLocations":["{{highRisk}}"],"minHistory":3}""");

    private static AnalysisResult Run(TransactionInput tx, IReadOnlyList<TransactionInput>? history, params RuleDefinition[] rules) =>
        new FraudAnalyzer().Analyze(tx, history ?? Array.Empty<TransactionInput>(), rules, Thresholds);

    // ---- AC-F1: LargeAmount ----
    [Theory]
    [InlineData(10_000_00, true)]
    [InlineData(10_000_01, true)]
    [InlineData(9_999_99, false)]
    public void Analyze_LargeAmountBoundary_FlagsOnlyAtOrAboveThreshold(long amount, bool flagged)
    {
        var result = Run(Tx(amount), null, Large());
        result.Flags.Any(f => f.RuleCode == "LARGE").Should().Be(flagged);
    }

    // ---- AC-F1: RepeatedTransaction ----
    [Fact]
    public void Analyze_ThirdIdenticalTransactionInWindow_FlagsRepeated()
    {
        var history = new[] { Tx(at: Now.AddMinutes(-2)), Tx(at: Now.AddMinutes(-5)) };
        var result = Run(Tx(), history, Repeated());
        result.Flags.Should().ContainSingle(f => f.RuleCode == "REPEAT");
    }

    [Fact]
    public void Analyze_OnlyTwoIdenticalTransactionsInWindow_DoesNotFlagRepeated()
    {
        var history = new[] { Tx(at: Now.AddMinutes(-2)) };
        Run(Tx(), history, Repeated()).Flags.Should().BeEmpty();
    }

    [Fact]
    public void Analyze_IdenticalTransactionsOutsideWindow_DoesNotFlagRepeated()
    {
        var history = new[] { Tx(at: Now.AddMinutes(-11)), Tx(at: Now.AddMinutes(-30)) };
        Run(Tx(), history, Repeated()).Flags.Should().BeEmpty();
    }

    [Fact]
    public void Analyze_SameWindowDifferentAmountOrCounterparty_DoesNotFlagRepeated()
    {
        var history = new[] { Tx(amount: 1, at: Now.AddMinutes(-1)), Tx(counterparty: "Other", at: Now.AddMinutes(-2)) };
        Run(Tx(), history, Repeated()).Flags.Should().BeEmpty();
    }

    // ---- AC-F1: SuspiciousPattern (structuring just below threshold) ----
    [Fact]
    public void Analyze_ThreeJustBelowThresholdAmountsIn24h_FlagsPattern()
    {
        var band = 9_500_00;
        var history = new[] { Tx(band, at: Now.AddHours(-3)), Tx(9_200_00, at: Now.AddHours(-10)) };
        Run(Tx(band), history, Pattern()).Flags.Should().ContainSingle(f => f.RuleCode == "PATTERN");
    }

    [Fact]
    public void Analyze_TwoJustBelowThresholdAmounts_DoesNotFlagPattern()
    {
        var history = new[] { Tx(9_500_00, at: Now.AddHours(-3)) };
        Run(Tx(9_500_00), history, Pattern()).Flags.Should().BeEmpty();
    }

    [Fact]
    public void Analyze_CurrentAmountOutsideBand_DoesNotFlagPatternEvenWithBandHistory()
    {
        var history = new[] { Tx(9_500_00, at: Now.AddHours(-1)), Tx(9_400_00, at: Now.AddHours(-2)) };
        Run(Tx(1_000_00), history, Pattern()).Flags.Should().BeEmpty();
    }

    [Theory]
    [InlineData(9_000_00, true)]   // lower bound inclusive (90%)
    [InlineData(8_999_99, false)]
    [InlineData(9_999_99, true)]
    [InlineData(10_000_00, false)] // at threshold belongs to LargeAmount, not structuring
    public void Analyze_PatternBandBoundaries_AreInclusiveLowerExclusiveUpper(long amount, bool flagged)
    {
        var history = new[] { Tx(amount, at: Now.AddHours(-1)), Tx(amount, at: Now.AddHours(-2)) };
        Run(Tx(amount), history, Pattern()).Flags.Any().Should().Be(flagged);
    }

    // ---- AC-F1: UnusualLocation ----
    [Fact]
    public void Analyze_HighRiskLocation_FlagsLocation()
    {
        Run(Tx(location: "xx-high"), null, Location()).Flags.Should().ContainSingle(f => f.RuleCode == "LOC");
    }

    [Fact]
    public void Analyze_LocationDiffersFromMostFrequentWithEnoughHistory_FlagsLocation()
    {
        var history = Enumerable.Range(1, 4).Select(i => Tx(location: "US-NY", at: Now.AddDays(-i))).ToArray();
        Run(Tx(location: "FR-PAR"), history, Location()).Flags.Should().ContainSingle(f => f.RuleCode == "LOC");
    }

    [Fact]
    public void Analyze_LocationMatchesMostFrequent_DoesNotFlagLocation()
    {
        var history = Enumerable.Range(1, 4).Select(i => Tx(location: "US-NY", at: Now.AddDays(-i))).ToArray();
        Run(Tx(location: "us-ny"), history, Location()).Flags.Should().BeEmpty();
    }

    [Fact]
    public void Analyze_LocationDiffersButTooLittleHistory_DoesNotFlagLocation()
    {
        var history = new[] { Tx(location: "US-NY", at: Now.AddDays(-1)) };
        Run(Tx(location: "FR-PAR"), history, Location()).Flags.Should().BeEmpty();
    }

    // ---- AC-F2: scoring and level ----
    [Theory]
    [InlineData(29, RiskLevel.Low)]
    [InlineData(30, RiskLevel.Medium)]
    [InlineData(59, RiskLevel.Medium)]
    [InlineData(60, RiskLevel.High)]
    [InlineData(100, RiskLevel.High)]
    public void Analyze_ScoreAtThresholds_MapsToExpectedLevel(int weight, RiskLevel expected)
    {
        var result = Run(Tx(20_000_00), null, Large(weight: weight));
        result.Score.Should().Be(weight);
        result.Level.Should().Be(expected);
    }

    [Fact]
    public void Analyze_MultipleMatches_SumsWeights()
    {
        var history = new[] { Tx(20_000_00, at: Now.AddMinutes(-1)), Tx(20_000_00, at: Now.AddMinutes(-2)) };
        var result = Run(Tx(20_000_00), history, Large(weight: 40), Repeated(weight: 25));
        result.Score.Should().Be(65);
        result.Level.Should().Be(RiskLevel.High);
        result.Flags.Should().HaveCount(2);
        result.Flags.Should().OnlyContain(f => !string.IsNullOrWhiteSpace(f.Reason));
    }

    [Fact]
    public void Analyze_NoMatches_IsCleanWithNoLevel()
    {
        var result = Run(Tx(), null, Large(), Repeated(), Pattern(), Location());
        result.IsClean.Should().BeTrue();
        result.Level.Should().BeNull();
        result.Score.Should().Be(0);
    }

    // ---- AC-F3: disabled rules and parameter changes ----
    [Fact]
    public void Analyze_DisabledRule_DoesNotFire()
    {
        Run(Tx(20_000_00), null, Large(enabled: false)).IsClean.Should().BeTrue();
    }

    [Fact]
    public void Analyze_ChangedParameters_TakeEffectOnNextAnalysis()
    {
        var tx = Tx(20_000_00);
        Run(tx, null, Large(threshold: 10_000_00)).IsClean.Should().BeFalse();
        Run(tx, null, Large(threshold: 50_000_00)).IsClean.Should().BeTrue();
    }

    [Fact]
    public void Analyze_MalformedRuleParameters_ThrowsInvalidRuleParametersException()
    {
        var bad = new RuleDefinition("LARGE", FraudRuleType.LargeAmount, true, 10, "{not json");
        var act = () => Run(Tx(), null, bad);
        act.Should().Throw<InvalidRuleParametersException>();
    }
}
