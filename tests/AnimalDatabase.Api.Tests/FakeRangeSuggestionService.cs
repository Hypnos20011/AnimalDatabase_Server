using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

internal sealed class FakeRangeSuggestionService : IRangeSuggestionService
{
    public RangeSuggestionResult Result { get; set; } = new(null, []);
    public int Calls { get; private set; }
    public WikipediaImportResult? LastImport { get; private set; }
    public bool? LastTokenConfigured { get; private set; }
    public Exception? Failure { get; set; }

    public Task<RangeSuggestionResult> GetSuggestionAsync(WikipediaImportResult import, bool iucnTokenConfigured,
        CancellationToken cancellationToken = default)
    {
        Calls++;
        LastImport = import;
        LastTokenConfigured = iucnTokenConfigured;
        cancellationToken.ThrowIfCancellationRequested();
        if (Failure is not null)
        {
            return Task.FromException<RangeSuggestionResult>(Failure);
        }

        return Task.FromResult(Result);
    }
}