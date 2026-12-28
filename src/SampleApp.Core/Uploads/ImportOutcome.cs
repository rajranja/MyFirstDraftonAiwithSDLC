namespace SampleApp.Core.Uploads;

public sealed record ImportOutcome(
    string? StructuralError,
    int? BatchId,
    int RowsTotal,
    int RowsAccepted,
    int RowsFlagged,
    IReadOnlyList<ImportRowError> RowErrors)
{
    public int RowsRejected => RowErrors.Count;

    public bool IsRejected => StructuralError is not null;

    public static ImportOutcome Rejected(string message) =>
        new(message, null, 0, 0, 0, Array.Empty<ImportRowError>());
}
