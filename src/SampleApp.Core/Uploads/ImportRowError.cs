namespace SampleApp.Core.Uploads;

/// <summary>A rejected row. <see cref="RowNumber"/> counts the header as row 1, as a spreadsheet would.</summary>
public sealed record ImportRowError(int RowNumber, string Message);
