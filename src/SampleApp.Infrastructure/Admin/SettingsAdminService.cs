using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SampleApp.Core.Admin;
using SampleApp.Infrastructure.Data;

namespace SampleApp.Infrastructure.Admin;

public sealed class SettingsAdminService : ISettingsAdminService
{
    private readonly AppDbContext _db;
    private readonly ILogger<SettingsAdminService> _logger;

    public SettingsAdminService(AppDbContext db, ILogger<SettingsAdminService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<IReadOnlyList<SettingItem>> GetAllAsync(CancellationToken cancellationToken)
    {
        var keys = SettingsValidator.Keys;
        var rows = await _db.Settings.AsNoTracking().Where(s => keys.Contains(s.Key)).ToListAsync(cancellationToken);
        return keys
            .Select(key => rows.FirstOrDefault(r => r.Key == key))
            .Where(row => row is not null)
            .Select(row => new SettingItem(row!.Key, SettingsValidator.Label(row.Key), row.Value, row.Description))
            .ToList();
    }

    public async Task<SettingsUpdateResult> UpdateAsync(IReadOnlyDictionary<string, string> submitted, CancellationToken cancellationToken)
    {
        var keys = SettingsValidator.Keys;
        var rows = await _db.Settings.Where(s => keys.Contains(s.Key)).ToListAsync(cancellationToken);

        // Validate the merged picture (stored values overridden by the submitted ones) so cross-checks such as
        // "medium below high" also hold when only one of the two values is submitted.
        var merged = rows.ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal);
        foreach (var (key, value) in submitted)
        {
            merged[key] = value;
        }

        var errors = SettingsValidator.Validate(merged);
        if (errors.Count > 0)
        {
            return new SettingsUpdateResult(errors);
        }

        var changed = 0;
        foreach (var row in rows.Where(r => submitted.ContainsKey(r.Key)))
        {
            var value = SettingsValidator.Normalise(submitted[row.Key]);
            if (row.Value != value)
            {
                row.Value = value;
                changed++;
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("System settings updated ({ChangedCount} changed)", changed);
        return new SettingsUpdateResult(new Dictionary<string, string>());
    }
}
