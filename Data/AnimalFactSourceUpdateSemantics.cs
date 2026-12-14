using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Data;

public static class AnimalFactSourceUpdateSemantics
{
    public static IReadOnlyList<string> FindInvalidatedFacts(IEnumerable<string> storedFacts, Animal existingAnimal,
        CreateAnimalRequest request)
    {
        return storedFacts.Where(fact =>
        {
            var oldValues = GetFactValues(existingAnimal, fact);
            var newValues = GetFactValues(request, fact);
            return newValues.Min is null && newValues.Max is null || oldValues != newValues;
        }).ToArray();
    }

    private static (decimal? Min, decimal? Max) GetFactValues(Animal animal, string fact)
    {
        return fact switch
        {
            "length" => (animal.LengthMmMin, animal.LengthMmMax),
            "height" => (animal.HeightMmMin, animal.HeightMmMax),
            "weight" => (animal.WeightGramsMin, animal.WeightGramsMax),
            "lifespan" => (animal.LifespanMonthsMin, animal.LifespanMonthsMax),
            "wingspan" => (animal.WingspanMmMin, animal.WingspanMmMax),
            "leg_span" => (animal.LegSpanMmMin, animal.LegSpanMmMax),
            _ => (null, null)
        };
    }

    private static (decimal? Min, decimal? Max) GetFactValues(CreateAnimalRequest request, string fact)
    {
        return fact switch
        {
            "length" => (request.LengthMmMin, request.LengthMmMax),
            "height" => (request.HeightMmMin, request.HeightMmMax),
            "weight" => (request.WeightGramsMin, request.WeightGramsMax),
            "lifespan" => (request.LifespanMonthsMin, request.LifespanMonthsMax),
            "wingspan" => (request.WingspanMmMin, request.WingspanMmMax),
            "leg_span" => (request.LegSpanMmMin, request.LegSpanMmMax),
            _ => (null, null)
        };
    }
}