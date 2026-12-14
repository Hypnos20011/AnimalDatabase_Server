namespace AnimalDatabase.Api.Data;

public interface ITraitDatasetStore
{
    Task<IReadOnlyList<TraitDatasetMatch>> FindByScientificNameAsync(string scientificName,
        CancellationToken cancellationToken = default);

    Task<bool> ContainsDatasetAsync(string datasetKey, CancellationToken cancellationToken = default);
}