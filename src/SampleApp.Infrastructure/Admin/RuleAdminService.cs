using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SampleApp.Core.Admin;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;

namespace SampleApp.Infrastructure.Admin;

public sealed class RuleAdminService : IRuleAdminService
{
    private readonly AppDbContext _db;
    private readonly ILogger<RuleAdminService> _logger;

    public RuleAdminService(AppDbContext db, ILogger<RuleAdminService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<IReadOnlyList<RuleListItem>> ListAsync(CancellationToken cancellationToken) =>
        await _db.FraudRules.AsNoTracking()
            .OrderBy(r => r.Code)
            .Select(r => new RuleListItem(r.Id, r.Code, r.Name, r.Description, r.Type, r.ParametersJson, r.Weight, r.IsEnabled,
                _db.Flags.Count(f => f.FraudRuleId == r.Id)))
            .ToListAsync(cancellationToken);

    public Task<RuleListItem?> GetAsync(int id, CancellationToken cancellationToken) =>
        _db.FraudRules.AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new RuleListItem(r.Id, r.Code, r.Name, r.Description, r.Type, r.ParametersJson, r.Weight, r.IsEnabled,
                _db.Flags.Count(f => f.FraudRuleId == r.Id)))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<AdminOutcome> CreateAsync(RuleCreateInput input, CancellationToken cancellationToken)
    {
        var code = input.Code?.Trim() ?? string.Empty;
        if (!RuleParametersValidator.IsValidCode(code)
            || !TryClean(input.Name, input.Description, input.Weight, out var name, out var description))
        {
            return new AdminOutcome(AdminResult.InvalidInput);
        }

        var parameters = RuleParametersValidator.Validate(input.Type, input.ParametersJson);
        if (parameters.NormalisedJson is null)
        {
            return new AdminOutcome(AdminResult.InvalidInput);
        }

        // The Code column is NOCASE, so this comparison ignores case.
        if (await _db.FraudRules.AnyAsync(r => r.Code == code, cancellationToken))
        {
            return new AdminOutcome(AdminResult.Duplicate);
        }

        var rule = new FraudRule
        {
            Code = code,
            Name = name,
            Description = description,
            Type = input.Type,
            ParametersJson = parameters.NormalisedJson,
            Weight = input.Weight,
            IsEnabled = input.IsEnabled,
        };
        _db.FraudRules.Add(rule);
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Rule {RuleId} created", rule.Id);
        return new AdminOutcome(AdminResult.Success, rule.Id);
    }

    public async Task<AdminResult> UpdateAsync(int id, RuleUpdateInput input, CancellationToken cancellationToken)
    {
        var rule = await _db.FraudRules.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (rule is null)
        {
            return AdminResult.NotFound;
        }

        if (!TryClean(input.Name, input.Description, input.Weight, out var name, out var description))
        {
            return AdminResult.InvalidInput;
        }

        var parameters = RuleParametersValidator.Validate(rule.Type, input.ParametersJson);
        if (parameters.NormalisedJson is null)
        {
            return AdminResult.InvalidInput;
        }

        rule.Name = name;
        rule.Description = description;
        rule.ParametersJson = parameters.NormalisedJson;
        rule.Weight = input.Weight;
        rule.IsEnabled = input.IsEnabled;
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Rule {RuleId} updated", id);
        return AdminResult.Success;
    }

    public async Task<AdminResult> SetEnabledAsync(int id, bool enabled, CancellationToken cancellationToken)
    {
        var rule = await _db.FraudRules.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (rule is null)
        {
            return AdminResult.NotFound;
        }

        rule.IsEnabled = enabled;
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Rule {RuleId} enabled state set to {IsEnabled}", id, enabled);
        return AdminResult.Success;
    }

    public async Task<AdminResult> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        var rule = await _db.FraudRules.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (rule is null)
        {
            return AdminResult.NotFound;
        }

        if (await _db.Flags.AnyAsync(f => f.FraudRuleId == id, cancellationToken))
        {
            return AdminResult.InUse;
        }

        _db.FraudRules.Remove(rule);
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Rule {RuleId} deleted", id);
        return AdminResult.Success;
    }

    private static bool TryClean(string? rawName, string? rawDescription, int weight, out string name, out string description)
    {
        name = rawName?.Trim() ?? string.Empty;
        description = rawDescription?.Trim() ?? string.Empty;
        return name.Length is > 0 and <= IRuleAdminService.MaxNameLength
            && description.Length is > 0 and <= IRuleAdminService.MaxDescriptionLength
            && weight is >= IRuleAdminService.MinWeight and <= IRuleAdminService.MaxWeight;
    }
}
