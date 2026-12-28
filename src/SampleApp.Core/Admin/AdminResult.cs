namespace SampleApp.Core.Admin;

/// <summary>Outcome of an admin create, update or delete. The UI turns each value into a plain-language message.</summary>
public enum AdminResult
{
    Success = 0,
    NotFound,
    InvalidInput,

    /// <summary>The unique name, code or user name already exists (compared ignoring case).</summary>
    Duplicate,

    /// <summary>Other records reference this one, so it cannot be deleted; deactivate or disable it instead.</summary>
    InUse,

    /// <summary>Would leave the system without an active Admin.</summary>
    LastActiveAdmin,

    /// <summary>An admin may not delete or deactivate their own account.</summary>
    OwnAccount,
}

public sealed record AdminOutcome(AdminResult Result, int? Id = null)
{
    public bool Succeeded => Result == AdminResult.Success;
}
