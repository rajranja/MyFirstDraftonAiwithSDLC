namespace SampleApp.Core.Domain;

/// <summary>Keys of the <see cref="SystemSetting"/> table, so no magic strings are scattered through code.</summary>
public static class SettingKeys
{
    public const string RiskMediumThreshold = "Risk.MediumThreshold";
    public const string RiskHighThreshold = "Risk.HighThreshold";
    public const string UploadMaxFileSizeMb = "Upload.MaxFileSizeMb";
    public const string UploadMaxRows = "Upload.MaxRows";
    public const string DashboardDefaultRangeDays = "Dashboard.DefaultRangeDays";
}
