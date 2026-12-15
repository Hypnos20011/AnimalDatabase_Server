using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Data;

public static class AnimalFactSourceUpdateSemantics
{
    public static IReadOnlyList<string> FindInvalidatedFacts(IEnumerable<string> storedFacts, Animal existingAnimal,
        CreateAnimalRequest request)
    {
        return storedFacts.Where(fact =>
        {
            if (fact.Equals("range", StringComparison.OrdinalIgnoreCase))
            {
                var rangeSourceProvided = request.FactSources?.Any(source =>
                    source.Fact.Equals("range", StringComparison.OrdinalIgnoreCase)) == true;
                if (rangeSourceProvided)
                {
                    return false;
                }

                if (string.IsNullOrWhiteSpace(request.RangeRegion) && request.RangeAreas is not { Count: > 0 })
                {
                    return true;
                }

                return !string.Equals(existingAnimal.RangeRegion?.Trim(), request.RangeRegion?.Trim(),
                           StringComparison.Ordinal) ||
                       !string.Equals(RangeKindCatalog.ToStorage(existingAnimal.RangeKind),
                           RangeKindCatalog.ToStorage(request.RangeKind), StringComparison.Ordinal) ||
                       !GetRangeAreas(existingAnimal.RangeAreas).SequenceEqual(GetRangeAreas(request.RangeAreas),
                           StringComparer.Ordinal);
            }

            var oldValues = GetFactValues(existingAnimal, fact);
            var newValues = GetFactValues(request, fact);
            return (newValues.Min is null && newValues.Max is null) || oldValues != newValues;
        }).ToArray();
    }

    private static string[] GetRangeAreas(IEnumerable<string>? rangeAreas)
    {
        return (rangeAreas ?? []).Distinct(StringComparer.Ordinal).OrderBy(area => area, StringComparer.Ordinal)
            .ToArray();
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