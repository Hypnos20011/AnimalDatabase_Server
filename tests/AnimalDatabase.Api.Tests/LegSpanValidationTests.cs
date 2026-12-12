using System.ComponentModel.DataAnnotations;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class LegSpanValidationTests
{
    private static List<ValidationResult> Validate(decimal? min = null, decimal? max = null,
        string? taxonomicClass = null)
    {
        var request = new CreateAnimalRequest
        {
            CommonName = "Okapi",
            Habitat = "Forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            TaxonomicClass = taxonomicClass,
            LegSpanMmMin = min,
            LegSpanMmMax = max
        };
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), results, true);
        return results;
    }

    [Fact]
    public void Null_leg_span_is_accepted()
    {
        Assert.Empty(Validate());
    }

    [Fact]
    public void Zero_leg_span_is_accepted()
    {
        Assert.Empty(Validate(0m, 0m));
    }

    [Fact]
    public void Maximum_column_value_is_accepted()
    {
        Assert.Empty(Validate(9999999.99m, 9999999.99m));
    }

    [Fact]
    public void Negative_minimum_is_rejected()
    {
        var error = Assert.Single(Validate(-0.01m));
        Assert.Contains(nameof(CreateAnimalRequest.LegSpanMmMin), error.MemberNames);
    }

    [Fact]
    public void Maximum_above_the_column_limit_is_rejected()
    {
        var error = Assert.Single(Validate(max: 10000000m));
        Assert.Contains(nameof(CreateAnimalRequest.LegSpanMmMax), error.MemberNames);
    }

    [Fact]
    public void Minimum_above_maximum_is_rejected_for_the_minimum_member()
    {
        var error = Assert.Single(Validate(100m, 50m));
        Assert.Equal(nameof(CreateAnimalRequest.LegSpanMmMin), Assert.Single(error.MemberNames));
    }

    [Fact]
    public void Minimum_equal_to_maximum_is_accepted()
    {
        Assert.Empty(Validate(50m, 50m));
    }

    [Fact]
    public void Leg_span_is_not_restricted_by_taxonomic_class()
    {
        Assert.Empty(Validate(100m, 200m, "mammal"));
    }

    [Fact]
    public void Minimum_without_maximum_is_accepted()
    {
        Assert.Empty(Validate(min: 100m));
    }

    [Fact]
    public void Maximum_without_minimum_is_accepted()
    {
        Assert.Empty(Validate(max: 200m));
    }
}