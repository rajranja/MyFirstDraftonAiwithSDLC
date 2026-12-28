using Microsoft.AspNetCore.Mvc.Rendering;
using SampleApp.Core.Transactions;

namespace SampleApp.Web.Models;

public sealed record TransactionListViewModel(
    TransactionListFilter Filter,
    PagedResult<TransactionListItem> Result,
    PaginationViewModel Pagination,
    IReadOnlyList<CategoryOption> Categories,
    bool CanAdd);

public sealed record TransactionDetailsViewModel(TransactionDetail Detail, bool CanRerun);
