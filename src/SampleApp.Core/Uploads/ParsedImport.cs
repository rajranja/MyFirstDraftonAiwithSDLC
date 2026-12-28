namespace SampleApp.Core.Uploads;

/// <summary>
/// Result of parsing a CSV. A non-null <see cref="StructuralError"/> means the whole file is rejected
/// (the other members are then empty).
/// </summary>
public sealed record ParsedImport(
    string? StructuralError,
    int RowsTotal,
    IReadOnlyList<ParsedRow> Accepted,
    IReadOnlyList<ImportRowError> Rejected)
{
    public static ParsedImport Structural(string message) =>
        new(message, 0, Array.Empty<ParsedRow>(), Array.Empty<ImportRowError>());
}
