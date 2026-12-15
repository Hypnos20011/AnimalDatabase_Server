using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public interface IPaleobiologyDatabase
{
    Task<ExtinctAnimalSuggestionResponse> LookupAsync(string scientificName, CancellationToken cancellationToken = default);
}
