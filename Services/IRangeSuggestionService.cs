using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public interface IRangeSuggestionService
{
    Task<RangeSuggestionResult> GetSuggestionAsync(WikipediaImportResult import, bool iucnTokenConfigured,
        CancellationToken cancellationToken = default);
}

public sealed record RangeSuggestionResult(RangeSuggestion? Suggestion, IReadOnlyList<RangeSourceTried> SourcesTried);