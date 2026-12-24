using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace SampleApp.Infrastructure.Data;

/// <summary>Nullable twin of <see cref="UtcDateTimeConverter"/>: <c>DateTime?</c> is a separate type for EF conventions.</summary>
public sealed class UtcNullableDateTimeConverter : ValueConverter<DateTime?, DateTime?>
{
    public UtcNullableDateTimeConverter()
        : base(value => ToUtc(value), value => AsUtc(value))
    {
    }

    private static DateTime? ToUtc(DateTime? value) =>
        value.HasValue ? (value.Value.Kind == DateTimeKind.Local ? value.Value.ToUniversalTime() : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)) : null;

    private static DateTime? AsUtc(DateTime? value) =>
        value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : null;
}
