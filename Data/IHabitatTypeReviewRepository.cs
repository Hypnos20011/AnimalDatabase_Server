using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Data;

public interface IHabitatTypeReviewRepository
{
    Task<IReadOnlyList<HabitatTypeReviewAnimal>> GetHabitatReviewAnimalsAsync(CancellationToken cancellationToken);

    Task<HabitatTypeAppendResult> AppendHabitatTypesAsync(int animalId, IReadOnlyList<string> habitatTypes,
        CancellationToken cancellationToken);
}