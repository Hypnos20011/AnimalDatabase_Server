using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public interface IPaleobiologyDatabase
{
    Task<DinosaurSuggestionResponse> LookupAsync(string scientificName, CancellationToken cancellationToken = default);
}
