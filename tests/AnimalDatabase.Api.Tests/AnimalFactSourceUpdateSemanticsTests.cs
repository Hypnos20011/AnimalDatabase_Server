using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class AnimalFactSourceUpdateSemanticsTests
{
    [Theory]
    [InlineData("length")]
    [InlineData("height")]
    [InlineData("weight")]
    [InlineData("lifespan")]
    [InlineData("wingspan")]
    [InlineData("leg_span")]
    public void Unchanged_fact_values_keep_their_source_when_fact_sources_are_absent(string fact)
    {
        var existing = new Animal();
        var request = new CreateAnimalRequest();
        SetFact(existing, fact, 1m, 2m);
        SetFact(request, fact, 1m, 2m);

        var invalidated = AnimalFactSourceUpdateSemantics.FindInvalidatedFacts([fact], existing, request);

        Assert.Empty(invalidated);
    }

    [Fact]
    public void Changed_or_empty_values_remove_only_their_stored_fact_sources()
    {
        var existing = new Animal { LengthMmMin = 100m, LengthMmMax = 200m, WeightGramsMax = 300m };
        var request = new CreateAnimalRequest { LengthMmMin = 100m, LengthMmMax = 250m };

        var invalidated = AnimalFactSourceUpdateSemantics.FindInvalidatedFacts(["length", "weight"], existing,
            request);

        Assert.Equal(new[] { "length", "weight" }, invalidated);
    }

    [Fact]
    public void Unchanged_range_text_kind_and_area_set_keep_the_range_source_when_it_is_omitted()
    {
        var existing = new Animal
        {
            RangeRegion = "Kenya and Tanzania",
            RangeKind = RangeKindCatalog.FoundIn,
            RangeAreas = ["africa", "oceania"]
        };
        var request = new CreateAnimalRequest
        {
            RangeRegion = " Kenya and Tanzania ",
            RangeKind = RangeKindCatalog.FoundIn,
            RangeAreas = ["oceania", "africa"]
        };

        var invalidated = AnimalFactSourceUpdateSemantics.FindInvalidatedFacts(["range"], existing, request);

        Assert.Empty(invalidated);
    }

    [Fact]
    public void Changed_range_region_kind_or_areas_remove_the_range_source()
    {
        var existing = new Animal
        {
            RangeRegion = "Kenya",
            RangeKind = RangeKindCatalog.FoundIn,
            RangeAreas = ["africa"]
        };
        var requests = new[]
        {
            new CreateAnimalRequest
            {
                RangeRegion = "Tanzania", RangeKind = RangeKindCatalog.FoundIn, RangeAreas = ["africa"]
            },
            new CreateAnimalRequest
            {
                RangeRegion = "Kenya", RangeKind = RangeKindCatalog.EndemicTo, RangeAreas = ["africa"]
            },
            new CreateAnimalRequest
            {
                RangeRegion = "Kenya", RangeKind = RangeKindCatalog.FoundIn, RangeAreas = ["asia"]
            },
            new CreateAnimalRequest()
        };

        foreach (var request in requests)
        {
            Assert.Equal("range", Assert.Single(AnimalFactSourceUpdateSemantics.FindInvalidatedFacts(
                ["range"], existing, request)));
        }
    }

    [Fact]
    public void A_range_source_in_the_request_replaces_instead_of_invalidating_the_existing_one()
    {
        var existing = new Animal { RangeRegion = "Kenya", RangeKind = RangeKindCatalog.FoundIn };
        var request = new CreateAnimalRequest
        {
            RangeRegion = "Tanzania",
            RangeKind = RangeKindCatalog.FoundIn,
            FactSources = [new AnimalFactSource { Fact = "range", SourceKind = "manual" }]
        };

        Assert.Empty(AnimalFactSourceUpdateSemantics.FindInvalidatedFacts(["range"], existing, request));
    }

    private static void SetFact(Animal animal, string fact, decimal? min, decimal? max)
    {
        switch (fact)
        {
            case "length":
                animal.LengthMmMin = min;
                animal.LengthMmMax = max;
                break;
            case "height":
                animal.HeightMmMin = min;
                animal.HeightMmMax = max;
                break;
            case "weight":
                animal.WeightGramsMin = min;
                animal.WeightGramsMax = max;
                break;
            case "lifespan":
                animal.LifespanMonthsMin = min;
                animal.LifespanMonthsMax = max;
                break;
            case "wingspan":
                animal.WingspanMmMin = min;
                animal.WingspanMmMax = max;
                break;
            case "leg_span":
                animal.LegSpanMmMin = min;
                animal.LegSpanMmMax = max;
                break;
        }
    }

    private static void SetFact(CreateAnimalRequest request, string fact, decimal? min, decimal? max)
    {
        switch (fact)
        {
            case "length":
                request.LengthMmMin = min;
                request.LengthMmMax = max;
                break;
            case "height":
                request.HeightMmMin = min;
                request.HeightMmMax = max;
                break;
            case "weight":
                request.WeightGramsMin = min;
                request.WeightGramsMax = max;
                break;
            case "lifespan":
                request.LifespanMonthsMin = min;
                request.LifespanMonthsMax = max;
                break;
            case "wingspan":
                request.WingspanMmMin = min;
                request.WingspanMmMax = max;
                break;
            case "leg_span":
                request.LegSpanMmMin = min;
                request.LegSpanMmMax = max;
                break;
        }
    }
}