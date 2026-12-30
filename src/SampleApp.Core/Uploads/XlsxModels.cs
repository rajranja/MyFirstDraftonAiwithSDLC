namespace SampleApp.Core.Uploads;

/// <summary>Size limits for unpacking a workbook. The defaults suit the largest upload the settings allow.</summary>
public sealed record XlsxLimits(
    long MaxSheetBytes = 256L * 1024 * 1024,
    long MaxSharedStringBytes = 64L * 1024 * 1024,
    long MaxSmallPartBytes = 4L * 1024 * 1024,
    int MaxEntries = 500,
    int MaxTotalCells = 5_000_000);

/// <summary>Rows read from the first visible sheet, or a plain-language error. Error text never contains file content.</summary>
public sealed record XlsxReadResult(IReadOnlyList<SourceRow> Rows, string? Error)
{
    public static XlsxReadResult Fail(string error) => new(Array.Empty<SourceRow>(), error);
}
