namespace SampleApp.Core.Admin;

public sealed record CategoryInput(string Name, string? Description, bool IsActive);

public sealed record CategoryListItem(int Id, string Name, string? Description, bool IsActive, int TransactionCount);
