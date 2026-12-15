using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public interface IExtinctAnimalWikipediaDrafts
{
    Task<ExtinctAnimalWikipediaDraft?> ImportAsync(string query, CancellationToken cancellationToken = default);
}
