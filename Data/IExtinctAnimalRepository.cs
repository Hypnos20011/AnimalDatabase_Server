using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;

namespace AnimalDatabase.Api.Data;

public interface IExtinctAnimalRepository
{
    Task<IReadOnlyList<ExtinctAnimal>> GetAllAsync(Role? viewer, string? period, string? diet, string? group,
        CancellationToken cancellationToken);

    Task<PagedResult<ExtinctAnimal>> GetPageAsync(Role? viewer, string? period, string? diet, string? group,
        int page, int pageSize, CancellationToken cancellationToken);

    Task<ExtinctAnimal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken);

    Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken);

    Task<IReadOnlyList<ExtinctAnimalImage>> GetImagesByExtinctAnimalIdAsync(int dinosaurId, Role? viewer,
        CancellationToken cancellationToken);

    Task<ExtinctAnimalCreateResult> CreateAsync(CreateExtinctAnimalRequest request, IReadOnlyList<AnimalImage> images,
        Role submitter, CancellationToken cancellationToken);

    Task<ExtinctAnimalWriteResult> UpdateAsync(int id, CreateExtinctAnimalRequest request, IReadOnlyList<AnimalImage> images,
        Role editor, CancellationToken cancellationToken);

    Task<ExtinctAnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly, CancellationToken cancellationToken);

    Task<IReadOnlyList<ExtinctAnimal>> GetPendingAsync(CancellationToken cancellationToken);

    Task<PagedResult<ExtinctAnimal>> GetPendingPageAsync(int page, int pageSize,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ExtinctAnimalNameRow>> ListNamesAsync(CancellationToken cancellationToken);

    Task<ExtinctAnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken);

    Task<ExtinctAnimalReviewResult> RejectAsync(int id, string? note, CancellationToken cancellationToken);
}
