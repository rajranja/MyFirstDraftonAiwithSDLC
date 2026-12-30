namespace SampleApp.Core.Reports;

public enum RangeNotice
{
    None = 0,

    /// <summary>The From date was after the To date, so the default range was used.</summary>
    Reversed,

    /// <summary>The range was longer than <see cref="DashboardRange.MaxDays"/> days, so the start was moved forward.</summary>
    Shortened,
}

public sealed record ResolvedRange(DateOnly From, DateOnly To, RangeNotice Notice);

/// <summary>Pure rules that turn the user's optional dates into the range the dashboard shows.</summary>
public static class DashboardRange
{
    public const int MaxDays = 366;

    public static ResolvedRange Resolve(DateOnly? from, DateOnly? to, int defaultDays, DateOnly today)
    {
        var days = Math.Clamp(defaultDays, 1, MaxDays);
        if (from is null && to is null)
        {
            return Default(today, days, RangeNotice.None);
        }

        var end = to ?? today;
        var start = from ?? end.AddDays(1 - days);
        if (start > end)
        {
            return Default(today, days, RangeNotice.Reversed);
        }

        if (end.DayNumber - start.DayNumber + 1 > MaxDays)
        {
            return new ResolvedRange(end.AddDays(1 - MaxDays), end, RangeNotice.Shortened);
        }

        return new ResolvedRange(start, end, RangeNotice.None);
    }

    private static ResolvedRange Default(DateOnly today, int days, RangeNotice notice) =>
        new(today.AddDays(1 - days), today, notice);
}
