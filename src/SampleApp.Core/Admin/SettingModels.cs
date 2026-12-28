namespace SampleApp.Core.Admin;

public sealed record SettingItem(string Key, string Label, string Value, string Description);

/// <summary>Errors are keyed by setting key. <see cref="Succeeded"/> is true only when nothing was wrong and everything was saved.</summary>
public sealed record SettingsUpdateResult(IReadOnlyDictionary<string, string> Errors)
{
    public bool Succeeded => Errors.Count == 0;
}
