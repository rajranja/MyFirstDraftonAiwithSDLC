namespace SampleApp.Core.Transactions;

public interface ITransactionService
{
    /// <summary>Saves the transaction, runs the enabled rules and creates an investigation when it is flagged.</summary>
    /// <returns>The outcome, or null when the category does not exist or is inactive.</returns>
    Task<TransactionOutcome?> CreateAsync(NewTransaction transaction, int createdByUserId, CancellationToken cancellationToken);

    /// <summary>Regenerates flags and risk without duplicating flags. Returns null when the transaction does not exist.</summary>
    Task<TransactionOutcome?> RerunRulesAsync(int transactionId, CancellationToken cancellationToken);

    Task<PagedResult<TransactionListItem>> ListAsync(TransactionListQuery query, CancellationToken cancellationToken);

    Task<TransactionDetail?> GetAsync(int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<CategoryOption>> GetActiveCategoriesAsync(CancellationToken cancellationToken);
}
