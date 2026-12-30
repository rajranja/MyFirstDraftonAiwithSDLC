namespace SampleApp.Core.Uploads;

/// <summary>
/// One row of an uploaded file as plain text cells, whatever the file format. <see cref="Number"/> is the row number
/// the user sees (the first row of the file or sheet is 1), so error messages point at the right row. Blank rows may be left out.
/// </summary>
public sealed record SourceRow(int Number, string[] Cells);
