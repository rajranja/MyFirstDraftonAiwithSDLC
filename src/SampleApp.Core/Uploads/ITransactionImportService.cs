namespace SampleApp.Core.Uploads;

public interface ITransactionImportService
{
    Task<ImportLimits> GetLimitsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Imports CSV text. Structural problems reject the whole file and save nothing; bad rows are rejected
    /// individually and the good rows are saved and analysed in one write.
    /// </summary>
    Task<ImportOutcome> ImportCsvAsync(string displayFileName, string csvText, int uploadedByUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Imports the first visible sheet of an .xlsx workbook with the same rules as CSV. Row numbers in errors are the
    /// sheet's own row numbers. A damaged or oversized workbook rejects the whole file and saves nothing.
    /// </summary>
    Task<ImportOutcome> ImportXlsxAsync(string displayFileName, byte[] data, int uploadedByUserId, CancellationToken cancellationToken);
}
