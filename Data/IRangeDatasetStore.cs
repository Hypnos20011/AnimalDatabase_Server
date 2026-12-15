namespace AnimalDatabase.Api.Data;

public interface IRangeDatasetStore
{
    Task<RangeDatasetLookupResult> FindByScientificNameAsync(string datasetKey, string scientificName,
        CancellationToken cancellationToken = default);
}

public sealed record RangeDatasetLookupResult(bool Available, RangeDatasetMatch? Match);