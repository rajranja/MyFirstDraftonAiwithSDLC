using SampleApp.Core.Transactions;

namespace SampleApp.Core.Uploads;

public sealed record ParsedRow(int RowNumber, NewTransaction Transaction, string? ExternalRef);
