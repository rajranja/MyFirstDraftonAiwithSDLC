using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SampleApp.Core.Admin;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;

namespace SampleApp.Infrastructure.Admin;

public sealed class CategoryAdminService : ICategoryAdminService
{
    private readonly AppDbContext _db;
    private readonly ILogger<CategoryAdminService> _logger;

    public CategoryAdminService(AppDbContext db, ILogger<CategoryAdminService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<IReadOnlyList<CategoryListItem>> ListAsync(CancellationToken cancellationToken) =>
        await _db.Categories.AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new CategoryListItem(c.Id, c.Name, c.Description, c.IsActive, _db.Transactions.Count(t => t.CategoryId == c.Id)))
            .ToListAsync(cancellationToken);

    public Task<CategoryListItem?> GetAsync(int id, CancellationToken cancellationToken) =>
        _db.Categories.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new CategoryListItem(c.Id, c.Name, c.Description, c.IsActive, _db.Transactions.Count(t => t.CategoryId == c.Id)))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<AdminOutcome> CreateAsync(CategoryInput input, CancellationToken cancellationToken)
    {
        if (!TryClean(input, out var name, out var description))
        {
            return new AdminOutcome(AdminResult.InvalidInput);
        }

        if (await _db.Categories.AnyAsync(c => c.Name == name, cancellationToken))
        {
            return new AdminOutcome(AdminResult.Duplicate);
        }

        var category = new TransactionCategory { Name = name, Description = description, IsActive = input.IsActive };
        _db.Categories.Add(category);
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Category {CategoryId} created", category.Id);
        return new AdminOutcome(AdminResult.Success, category.Id);
    }

    public async Task<AdminResult> UpdateAsync(int id, CategoryInput input, CancellationToken cancellationToken)
    {
        var category = await _db.Categories.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (category is null)
        {
            return AdminResult.NotFound;
        }

        if (!TryClean(input, out var name, out var description))
        {
            return AdminResult.InvalidInput;
        }

        // The column is NOCASE, so this comparison ignores case; the category's own row is excluded.
        if (await _db.Categories.AnyAsync(c => c.Name == name && c.Id != id, cancellationToken))
        {
            return AdminResult.Duplicate;
        }

        category.Name = name;
        category.Description = description;
        category.IsActive = input.IsActive;
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Category {CategoryId} updated", id);
        return AdminResult.Success;
    }

    public async Task<AdminResult> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        var category = await _db.Categories.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (category is null)
        {
            return AdminResult.NotFound;
        }

        if (await _db.Transactions.AnyAsync(t => t.CategoryId == id, cancellationToken))
        {
            return AdminResult.InUse;
        }

        _db.Categories.Remove(category);
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Category {CategoryId} deleted", id);
        return AdminResult.Success;
    }

    private static bool TryClean(CategoryInput input, out string name, out string? description)
    {
        name = input.Name?.Trim() ?? string.Empty;
        description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        return name.Length is > 0 and <= ICategoryAdminService.MaxNameLength
            && (description is null || description.Length <= ICategoryAdminService.MaxDescriptionLength);
    }
}
