namespace backend.Common;

public sealed record PagedResponse<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages)
{
    /// <summary>
    /// Clamps the requested page into range, like Django's Paginator.get_page:
    /// an empty result still has one (empty) page.
    /// </summary>
    public static (int Page, int TotalPages) Clamp(int requestedPage, int totalCount, int pageSize)
    {
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        return (Math.Clamp(requestedPage, 1, totalPages), totalPages);
    }
}
