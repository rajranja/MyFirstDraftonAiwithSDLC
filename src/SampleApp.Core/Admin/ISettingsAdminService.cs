namespace SampleApp.Core.Admin;

public interface ISettingsAdminService
{
    Task<IReadOnlyList<SettingItem>> GetAllAsync(CancellationToken cancellationToken);

    /// <summary>Validates the submitted values against the current ones and saves all of them, or none.</summary>
    Task<SettingsUpdateResult> UpdateAsync(IReadOnlyDictionary<string, string> submitted, CancellationToken cancellationToken);
}
