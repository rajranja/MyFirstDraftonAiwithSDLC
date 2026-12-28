using SampleApp.Core.Uploads;

namespace SampleApp.Web.Models;

/// <summary>The upload screen: the form, an optional error, and (after an import) the result.</summary>
public sealed record UploadViewModel(ImportLimits Limits, string? Error, ImportOutcome? Result)
{
    /// <summary>The result page lists at most this many rejected rows; the count above it is always the full number.</summary>
    public const int MaxErrorsShown = 100;
}
