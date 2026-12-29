using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;

namespace AnimalDatabase.Api.Data;

public interface IAnimalRepository
{
    Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer, CancellationToken cancellationToken);

    Task<PagedResult<Animal>> GetPageAsync(Role? viewer, int page, int pageSize,
        CancellationToken cancellationToken);

    Task<Animal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> GetEndemicPlacesAsync(CancellationToken cancellationToken);

    Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken);

    Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, UsedOnAnimal>> FindUsedImagesAsync(IReadOnlySet<string> identityKeys,
        Role? viewer, int? excludedAnimalId, CancellationToken cancellationToken);

    Task<AnimalCreateResult> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
        Role submitter, CancellationToken cancellationToken);

    Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
        Role editor, CancellationToken cancellationToken);


    Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly, CancellationToken cancellationToken);

    Task<IReadOnlyList<Animal>> GetPendingAsync(CancellationToken cancellationToken);

    Task<PagedResult<Animal>> GetPendingPageAsync(int page, int pageSize, CancellationToken cancellationToken);

    Task<AnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken);

    Task<AnimalReviewResult> RejectAsync(int id, string? note, CancellationToken cancellationToken);
}