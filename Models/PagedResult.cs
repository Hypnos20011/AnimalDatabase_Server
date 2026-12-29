namespace AnimalDatabase.Api.Models;

public static class Pagination
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 100;
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, long TotalCount, long TotalPages)
{
    public static PagedResult<T> Create(IReadOnlyList<T> items, int page, int pageSize, long totalCount)
    {
        var totalPages = totalCount / pageSize + (totalCount % pageSize == 0 ? 0 : 1);
        return new PagedResult<T>(items, page, pageSize, totalCount, totalPages);
    }
}