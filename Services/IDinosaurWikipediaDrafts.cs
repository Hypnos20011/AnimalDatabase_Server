using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public interface IDinosaurWikipediaDrafts
{
    Task<DinosaurWikipediaDraft?> ImportAsync(string query, CancellationToken cancellationToken = default);
}
