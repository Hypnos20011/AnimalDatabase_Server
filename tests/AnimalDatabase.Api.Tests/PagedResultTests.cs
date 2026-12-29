using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class PagedResultTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(50, 1)]
    [InlineData(51, 2)]
    [InlineData(100, 2)]
    [InlineData(101, 3)]
    public void Total_pages_round_up_and_empty_results_have_no_pages(long totalCount, long expectedTotalPages)
    {
        var result = PagedResult<string>.Create([], Pagination.DefaultPage, Pagination.DefaultPageSize, totalCount);

        Assert.Equal(Pagination.DefaultPage, result.Page);
        Assert.Equal(Pagination.DefaultPageSize, result.PageSize);
        Assert.Equal(totalCount, result.TotalCount);
        Assert.Equal(expectedTotalPages, result.TotalPages);
    }

    [Fact]
    public void Animal_page_queries_are_bounded_and_stably_ordered()
    {
        Assert.Contains("ORDER BY a.common_name, a.id LIMIT @PageSize OFFSET @Offset",
            AnimalRepository.AnimalPageSql);
        Assert.Contains("WHERE a.status IN @Statuses", AnimalRepository.AnimalCountSql);
        Assert.Contains("ORDER BY a.created_at, a.id LIMIT @PageSize OFFSET @Offset",
            AnimalRepository.PendingAnimalPageSql);
        Assert.Contains("WHERE status = @Status", AnimalRepository.PendingAnimalCountSql);
    }

    [Fact]
    public void Extinct_page_queries_keep_filters_and_stable_ordering()
    {
        Assert.Contains("d.status IN @Statuses", ExtinctAnimalRepository.ListCountSql);
        Assert.Contains("d.period = @Period", ExtinctAnimalRepository.ListCountSql);
        Assert.Contains("d.diet = @Diet", ExtinctAnimalRepository.ListCountSql);
        Assert.Contains("d.animal_group = @Group", ExtinctAnimalRepository.ListCountSql);
        Assert.Contains("ORDER BY d.common_name, d.id LIMIT @PageSize OFFSET @Offset",
            ExtinctAnimalRepository.PageSql);
        Assert.Contains("ORDER BY d.created_at, d.id LIMIT @PageSize OFFSET @Offset",
            ExtinctAnimalRepository.PendingPageSql);
        Assert.Contains("WHERE status = @Status", ExtinctAnimalRepository.PendingCountSql);
    }
}