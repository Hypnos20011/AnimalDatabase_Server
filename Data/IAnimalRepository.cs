using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;

namespace AnimalDatabase.Api.Data;

public interface IAnimalRepository
{
    Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer);

    Task<Animal?> GetByIdAsync(int id, Role? viewer);

    Task<IReadOnlyList<string>> GetEndemicPlacesAsync();

    Task<bool> IsVisibleAsync(int id, Role? viewer);

    Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer);
    Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId);

    Task<IReadOnlyDictionary<string, UsedOnAnimal>> FindUsedImagesAsync(IReadOnlySet<string> identityKeys,
        Role? viewer, int? excludedAnimalId = null);

    Task<AnimalCreateResult> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
        Role submitter);

    Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
        Role editor);


    Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly);

    Task<IReadOnlyList<Animal>> GetPendingAsync();

    Task<AnimalReviewResult> ApproveAsync(int id);

    Task<AnimalReviewResult> RejectAsync(int id, string? note);
}