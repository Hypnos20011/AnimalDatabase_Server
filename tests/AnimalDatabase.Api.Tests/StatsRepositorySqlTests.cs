using AnimalDatabase.Api.Data;

namespace AnimalDatabase.Api.Tests;

public class StatsRepositorySqlTests
{
    [Fact]
    public void Missing_range_count_includes_only_approved_animals_without_a_range_area()
    {
        var sql = StatsRepository.AnimalsMissingRangeAreasSql;

        Assert.Contains("a.status = 'approved'", sql);
        Assert.Contains("NOT EXISTS", sql);
        Assert.Contains("animal_range_areas r WHERE r.animal_id = a.id", sql);
    }
}