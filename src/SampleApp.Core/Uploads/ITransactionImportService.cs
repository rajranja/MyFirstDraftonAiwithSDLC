namespace SampleApp.Core.Uploads;

public interface ITransactionImportService
{
    Task<ImportLimits> GetLimitsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Imports CSV text. Structural problems reject the whole file and save nothing; bad rows are rejected
    /// individually and the good rows are saved and analysed in one write.
    /// </summary>
    Task<ImportOutcome> ImportCsvAsync(string displayFileName, string csvText, int uploadedByUserId, CancellationToken cancellationToken);
}
