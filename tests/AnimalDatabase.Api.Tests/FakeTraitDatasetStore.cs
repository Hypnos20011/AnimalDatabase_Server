using AnimalDatabase.Api.Data;

namespace AnimalDatabase.Api.Tests;

internal sealed class FakeTraitDatasetStore : ITraitDatasetStore
{
    public IReadOnlyList<TraitDatasetMatch> Matches { get; set; } = [];
    public HashSet<string> ExistingDatasetKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> LookedUpNames { get; } = [];
    public Exception? FindFailure { get; set; }
    public Exception? ContainsFailure { get; set; }

    public Task<IReadOnlyList<TraitDatasetMatch>> FindByScientificNameAsync(string scientificName,
        CancellationToken cancellationToken = default)
    {
        LookedUpNames.Add(scientificName);
        if (FindFailure is not null)
        {
            throw FindFailure;
        }

        return Task.FromResult(Matches);
    }

    public Task<bool> ContainsDatasetAsync(string datasetKey, CancellationToken cancellationToken = default)
    {
        if (ContainsFailure is not null)
        {
            throw ContainsFailure;
        }

        return Task.FromResult(ExistingDatasetKeys.Contains(datasetKey)
                              || Matches.Any(match => match.DatasetKey.Equals(datasetKey,
                                  StringComparison.OrdinalIgnoreCase)));
    }
}