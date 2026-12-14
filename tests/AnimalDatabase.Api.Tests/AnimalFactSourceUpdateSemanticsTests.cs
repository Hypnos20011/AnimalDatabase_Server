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