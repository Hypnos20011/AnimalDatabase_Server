using AnimalDatabase.Api.Data;

namespace AnimalDatabase.Api.Tests;

internal sealed class FakeRangeDatasetStore : IRangeDatasetStore
{
    public Dictionary<string, RangeDatasetMatch?> Matches { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> RequestedDatasetKeys { get; } = [];

    public Task<RangeDatasetLookupResult> FindByScientificNameAsync(string datasetKey, string scientificName,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequestedDatasetKeys.Add(datasetKey);
        return Task.FromResult(new RangeDatasetLookupResult(true, Matches.GetValueOrDefault(datasetKey)));
    }
}