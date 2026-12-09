using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Data;

public interface IIucnBackfillStore
{
    Task<IucnBackfillAnimal?> GetAnimalAsync(int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<IucnBackfillAnimal>> GetAnimalsForBackfillAsync(CancellationToken cancellationToken);

    Task<bool> UpdateIucnStatusAsync(int id, int? taxonId, string status, int assessmentId, int? assessmentYear,
        string version, CancellationToken cancellationToken);

    Task<string?> GetLatestRedListVersionAsync(CancellationToken cancellationToken);
}