namespace SampleApp.Web.Models;

/// <summary>Drives the shared pagination partial. <see cref="UrlFor"/> builds the link for a given page number.</summary>
public sealed record PaginationViewModel(int Page, int TotalPages, Func<int, string> UrlFor);
