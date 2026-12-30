using FluentAssertions;
using SampleApp.Core.Reports;

namespace SampleApp.UnitTests.Reports;

public sealed class DashboardRangeTests
{
    private static readonly DateOnly Today = new(2026, 6, 30);

    [Fact]
    public void Resolve_NoDates_UsesDefaultDaysEndingToday()
    {
        var range = DashboardRange.Resolve(null, null, 30, Today);

        range.Should().Be(new ResolvedRange(new DateOnly(2026, 6, 1), Today, RangeNotice.None));
    }

    [Fact]
    public void Resolve_OneDayDefault_IsJustToday()
    {
        DashboardRange.Resolve(null, null, 1, Today).Should().Be(new ResolvedRange(Today, Today, RangeNotice.None));
    }

    [Fact]
    public void Resolve_BothDates_AreUsedAsGiven()
    {
        var range = DashboardRange.Resolve(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), 30, Today);

        range.Should().Be(new ResolvedRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), RangeNotice.None));
    }

    [Fact]
    public void Resolve_SameDay_IsAllowed()
    {
        var day = new DateOnly(2026, 2, 2);

        DashboardRange.Resolve(day, day, 30, Today).Should().Be(new ResolvedRange(day, day, RangeNotice.None));
    }

    [Fact]
    public void Resolve_OnlyFrom_RunsToToday()
    {
        DashboardRange.Resolve(new DateOnly(2026, 6, 10), null, 30, Today).Should().Be(new ResolvedRange(new DateOnly(2026, 6, 10), Today, RangeNotice.None));
    }

    [Fact]
    public void Resolve_OnlyTo_StartsDefaultDaysBeforeIt()
    {
        var range = DashboardRange.Resolve(null, new DateOnly(2026, 3, 31), 7, Today);

        range.Should().Be(new ResolvedRange(new DateOnly(2026, 3, 25), new DateOnly(2026, 3, 31), RangeNotice.None));
    }

    [Fact]
    public void Resolve_FromAfterTo_FallsBackToDefaultWithNotice()
    {
        var range = DashboardRange.Resolve(new DateOnly(2026, 6, 20), new DateOnly(2026, 6, 1), 30, Today);

        range.Should().Be(new ResolvedRange(new DateOnly(2026, 6, 1), Today, RangeNotice.Reversed));
    }

    [Fact]
    public void Resolve_Exactly366Days_IsAllowed()
    {
        var to = new DateOnly(2026, 12, 31);
        var from = to.AddDays(-365);

        DashboardRange.Resolve(from, to, 30, Today).Should().Be(new ResolvedRange(from, to, RangeNotice.None));
    }

    [Fact]
    public void Resolve_Over366Days_MovesStartForwardWithNotice()
    {
        var to = new DateOnly(2026, 12, 31);

        var range = DashboardRange.Resolve(new DateOnly(2020, 1, 1), to, 30, Today);

        range.Should().Be(new ResolvedRange(to.AddDays(-365), to, RangeNotice.Shortened));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(5000, 366)]
    public void Resolve_OutOfRangeDefaultDays_AreClamped(int days, int expectedLength)
    {
        var range = DashboardRange.Resolve(null, null, days, Today);

        (range.To.DayNumber - range.From.DayNumber + 1).Should().Be(expectedLength);
    }
}
