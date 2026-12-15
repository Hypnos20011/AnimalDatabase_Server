using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;

namespace AnimalDatabase.Api.Data;

public interface IExtinctAnimalRepository
{
    Task<IReadOnlyList<ExtinctAnimal>> GetAllAsync(Role? viewer, string? period, string? diet, string? group);

    Task<ExtinctAnimal?> GetByIdAsync(int id, Role? viewer);

    Task<bool> IsVisibleAsync(int id, Role? viewer);

    Task<IReadOnlyList<ExtinctAnimalImage>> GetImagesByExtinctAnimalIdAsync(int dinosaurId, Role? viewer);

    Task<ExtinctAnimalCreateResult> CreateAsync(CreateExtinctAnimalRequest request, IReadOnlyList<AnimalImage> images,
        Role submitter);

    Task<ExtinctAnimalWriteResult> UpdateAsync(int id, CreateExtinctAnimalRequest request, IReadOnlyList<AnimalImage> images,
        Role editor);

    Task<ExtinctAnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly);

    Task<IReadOnlyList<ExtinctAnimal>> GetPendingAsync();

    Task<IReadOnlyList<ExtinctAnimalNameRow>> ListNamesAsync();

    Task<ExtinctAnimalReviewResult> ApproveAsync(int id);

    Task<ExtinctAnimalReviewResult> RejectAsync(int id, string? note);
}
