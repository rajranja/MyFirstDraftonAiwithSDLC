namespace SampleApp.Core.Uploads;

/// <summary>Upload limits taken from the <c>Upload.*</c> system settings.</summary>
public sealed record ImportLimits(long MaxFileBytes, int MaxRows);
