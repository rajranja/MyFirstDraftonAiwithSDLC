namespace SampleApp.Core.Admin;

public interface IRuleAdminService
{
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 1000;
    public const int MinWeight = 1;
    public const int MaxWeight = 100;

    Task<IReadOnlyList<RuleListItem>> ListAsync(CancellationToken cancellationToken);

    Task<RuleListItem?> GetAsync(int id, CancellationToken cancellationToken);

    Task<AdminOutcome> CreateAsync(RuleCreateInput input, CancellationToken cancellationToken);

    /// <summary>Changes apply to future analysis only; flags already recorded are not rewritten until a transaction is re-run.</summary>
    Task<AdminResult> UpdateAsync(int id, RuleUpdateInput input, CancellationToken cancellationToken);

    Task<AdminResult> SetEnabledAsync(int id, bool enabled, CancellationToken cancellationToken);

    /// <summary>Refused with <see cref="AdminResult.InUse"/> while any transaction flag references the rule; disable it instead.</summary>
    Task<AdminResult> DeleteAsync(int id, CancellationToken cancellationToken);
}
