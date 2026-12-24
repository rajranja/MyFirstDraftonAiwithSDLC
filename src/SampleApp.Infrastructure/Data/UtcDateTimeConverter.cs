using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace SampleApp.Infrastructure.Data;

/// <summary>Writes local times as UTC, treats unspecified times as already UTC, and always reads back as UTC.</summary>
public sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeConverter()
        : base(value => ToUtc(value), value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
    {
    }

    private static DateTime ToUtc(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
