namespace SampleApp.Core.Admin;

public interface ICategoryAdminService
{
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 500;

    Task<IReadOnlyList<CategoryListItem>> ListAsync(CancellationToken cancellationToken);

    Task<CategoryListItem?> GetAsync(int id, CancellationToken cancellationToken);

    Task<AdminOutcome> CreateAsync(CategoryInput input, CancellationToken cancellationToken);

    Task<AdminResult> UpdateAsync(int id, CategoryInput input, CancellationToken cancellationToken);

    /// <summary>Refused with <see cref="AdminResult.InUse"/> while any transaction uses the category.</summary>
    Task<AdminResult> DeleteAsync(int id, CancellationToken cancellationToken);
}
