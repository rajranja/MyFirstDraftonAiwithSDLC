namespace SampleApp.Core.Investigations;

public enum InvestigationActionResult
{
    Success = 0,
    NotFound,
    InvalidInput,
    InvalidTransition,

    /// <summary>The status the user saw is no longer the current one.</summary>
    StaleStatus,

    /// <summary>Releasing an investigation that is not assigned to the caller.</summary>
    NotAssignedToCaller,
}
