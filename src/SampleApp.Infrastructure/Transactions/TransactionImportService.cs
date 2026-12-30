using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SampleApp.Core.Domain;
using SampleApp.Core.FraudRules;
using SampleApp.Core.Uploads;
using SampleApp.Infrastructure.Data;

namespace SampleApp.Infrastructure.Transactions;

/// <summary>Imports parsed CSV rows: analyses each accepted row and saves the batch and transactions in one write.</summary>
public sealed class TransactionImportService : ITransactionImportService
{
    private const int DefaultMaxFileSizeMb = 5;
    private const int DefaultMaxRows = 5000;
    private const int MaxFileNameLength = 260;
    private const int RefLookupChunk = 500;

    private readonly AppDbContext _db;
    private readonly RuleRunner _runner;
    private readonly TimeProvider _time;
    private readonly ILogger<TransactionImportService> _logger;

    public TransactionImportService(AppDbContext db, RuleRunner runner, TimeProvider time, ILogger<TransactionImportService> logger)
    {
        _db = db;
        _runner = runner;
        _time = time;
        _logger = logger;
    }

    public async Task<ImportLimits> GetLimitsAsync(CancellationToken cancellationToken)
    {
        var values = await _db.Settings.AsNoTracking()
            .Where(s => s.Key == SettingKeys.UploadMaxFileSizeMb || s.Key == SettingKeys.UploadMaxRows)
            .ToDictionaryAsync(s => s.Key, s => s.Value, cancellationToken);

        var megabytes = ReadPositive(values, SettingKeys.UploadMaxFileSizeMb, DefaultMaxFileSizeMb);
        return new ImportLimits(megabytes * 1024L * 1024L, ReadPositive(values, SettingKeys.UploadMaxRows, DefaultMaxRows));
    }

    public async Task<ImportOutcome> ImportCsvAsync(string displayFileName, string csvText, int uploadedByUserId, CancellationToken cancellationToken)
    {
        var limits = await GetLimitsAsync(cancellationToken);
        var categories = await LoadActiveCategoriesAsync(cancellationToken);
        var now = _time.GetUtcNow().UtcDateTime;

        var parsed = CsvImportParser.Parse(csvText, limits.MaxRows, categories, now);
        return await PersistAsync(displayFileName, parsed, uploadedByUserId, now, cancellationToken);
    }

    public async Task<ImportOutcome> ImportXlsxAsync(string displayFileName, byte[] data, int uploadedByUserId, CancellationToken cancellationToken)
    {
        var limits = await GetLimitsAsync(cancellationToken);
        var read = XlsxReader.Read(data, limits.MaxRows);
        if (read.Error is not null)
        {
            return ImportOutcome.Rejected(read.Error);
        }

        var categories = await LoadActiveCategoriesAsync(cancellationToken);
        var now = _time.GetUtcNow().UtcDateTime;

        var parsed = CsvImportParser.ParseRows(read.Rows, limits.MaxRows, categories, now);
        return await PersistAsync(displayFileName, parsed, uploadedByUserId, now, cancellationToken);
    }

    private async Task<Dictionary<string, int>> LoadActiveCategoriesAsync(CancellationToken cancellationToken) =>
        await _db.Categories.AsNoTracking()
            .Where(c => c.IsActive)
            .ToDictionaryAsync(c => c.Name, c => c.Id, StringComparer.OrdinalIgnoreCase, cancellationToken);

    private async Task<ImportOutcome> PersistAsync(string displayFileName, ParsedImport parsed, int uploadedByUserId, DateTime now, CancellationToken cancellationToken)
    {
        if (parsed.StructuralError is not null)
        {
            return ImportOutcome.Rejected(parsed.StructuralError);
        }

        var rejected = parsed.Rejected.ToList();
        var accepted = new List<ParsedRow>();
        var alreadyImported = await FindImportedReferencesAsync(parsed.Accepted, cancellationToken);
        foreach (var row in parsed.Accepted)
        {
            if (row.ExternalRef is not null && alreadyImported.Contains(row.ExternalRef))
            {
                rejected.Add(new ImportRowError(row.RowNumber, $"ExternalRef '{row.ExternalRef}' was already imported."));
            }
            else
            {
                accepted.Add(row);
            }
        }

        rejected.Sort((a, b) => a.RowNumber.CompareTo(b.RowNumber));

        var batch = new UploadBatch
        {
            FileName = displayFileName.Length > MaxFileNameLength ? displayFileName[..MaxFileNameLength] : displayFileName,
            UploadedByUserId = uploadedByUserId,
            UploadedUtc = now,
            RowsTotal = parsed.RowsTotal,
            RowsAccepted = accepted.Count,
            RowsRejected = rejected.Count,
        };
        _db.UploadBatches.Add(batch);

        var ruleSet = await _runner.LoadRuleSetAsync(cancellationToken);
        var histories = new Dictionary<string, List<TransactionInput>>(StringComparer.Ordinal);
        var flagged = 0;
        foreach (var row in accepted)
        {
            var tx = row.Transaction;
            var entity = new Transaction
            {
                ExternalRef = row.ExternalRef,
                AccountId = tx.AccountId,
                CounterpartyName = tx.CounterpartyName,
                CategoryId = tx.CategoryId,
                AmountMinor = tx.AmountMinor,
                Currency = tx.Currency,
                TransactionUtc = tx.TransactionUtc,
                Location = tx.Location,
                Channel = tx.Channel,
                Source = TransactionSource.Upload,
                UploadBatch = batch,
                CreatedByUserId = uploadedByUserId,
                CreatedUtc = now,
            };

            if (!histories.TryGetValue(entity.AccountId, out var history))
            {
                history = await _runner.LoadHistoryAsync(entity.AccountId, excludeId: null, cancellationToken);
                histories[entity.AccountId] = history;
            }

            var result = _runner.Analyze(entity, history, ruleSet);
            RuleRunner.Apply(entity, result, ruleSet, now);
            if (!result.IsClean)
            {
                flagged++;
            }

            // Later rows of the same file see this one as history.
            history.Add(RuleRunner.ToInput(entity));
            _db.Transactions.Add(entity);
        }

        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Upload batch {BatchId} imported: {Total} rows, {Accepted} accepted, {Rejected} rejected, {Flagged} flagged",
            batch.Id, batch.RowsTotal, batch.RowsAccepted, batch.RowsRejected, flagged);
        return new ImportOutcome(null, batch.Id, batch.RowsTotal, accepted.Count, flagged, rejected);
    }

    private async Task<HashSet<string>> FindImportedReferencesAsync(IReadOnlyList<ParsedRow> rows, CancellationToken cancellationToken)
    {
        var references = rows.Where(r => r.ExternalRef is not null).Select(r => r.ExternalRef!).Distinct(StringComparer.Ordinal).ToList();
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chunk in references.Chunk(RefLookupChunk))
        {
            var existing = await _db.Transactions.AsNoTracking()
                .Where(t => t.Source == TransactionSource.Upload && t.ExternalRef != null && chunk.Contains(t.ExternalRef))
                .Select(t => t.ExternalRef!)
                .ToListAsync(cancellationToken);
            found.UnionWith(existing);
        }

        return found;
    }

    private static int ReadPositive(Dictionary<string, string> values, string key, int fallback) =>
        values.TryGetValue(key, out var raw)
        && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
        && number > 0
            ? number
            : fallback;
}
