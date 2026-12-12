using AnimalDatabase.Api.Data;

namespace AnimalDatabase.Api.Tests;

public class StatsRepositorySqlTests
{
    [Fact]
    public void Iucn_status_counts_label_null_rows_as_not_set()
    {
        Assert.Contains("COALESCE(iucn_status, 'not set')", StatsRepository.IucnStatusCountsSql);
        Assert.DoesNotContain("unknown", StatsRepository.IucnStatusCountsSql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Missing_range_count_includes_only_approved_animals_without_a_range_area()
    {
        var sql = StatsRepository.AnimalsMissingRangeAreasSql;

        Assert.Contains("a.status = 'approved'", sql);
        Assert.Contains("NOT EXISTS", sql);
        Assert.Contains("animal_range_areas r WHERE r.animal_id = a.id", sql);
    }
}