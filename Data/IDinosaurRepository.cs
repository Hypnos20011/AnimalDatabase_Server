using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;

namespace AnimalDatabase.Api.Data;

public interface IDinosaurRepository
{
    Task<IReadOnlyList<Dinosaur>> GetAllAsync(Role? viewer, string? period, string? diet);

    Task<Dinosaur?> GetByIdAsync(int id, Role? viewer);

    Task<bool> IsVisibleAsync(int id, Role? viewer);

    Task<IReadOnlyList<DinosaurImage>> GetImagesByDinosaurIdAsync(int dinosaurId, Role? viewer);

    Task<DinosaurCreateResult> CreateAsync(CreateDinosaurRequest request, IReadOnlyList<AnimalImage> images,
        Role submitter);

    Task<DinosaurWriteResult> UpdateAsync(int id, CreateDinosaurRequest request, IReadOnlyList<AnimalImage> images,
        Role editor);

    Task<DinosaurDeleteResult> DeleteAsync(int id, bool pendingTesterOnly);

    Task<IReadOnlyList<Dinosaur>> GetPendingAsync();

    Task<IReadOnlyList<DinosaurNameRow>> ListNamesAsync();

    Task<DinosaurReviewResult> ApproveAsync(int id);

    Task<DinosaurReviewResult> RejectAsync(int id, string? note);
}
