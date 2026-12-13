using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Data;

public interface IHabitatTypeReviewRepository
{
    Task<IReadOnlyList<HabitatTypeReviewAnimal>> GetHabitatReviewAnimalsAsync();

    Task<HabitatTypeAppendResult> AppendHabitatTypesAsync(int animalId, IReadOnlyList<string> habitatTypes);
}