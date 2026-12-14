using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

internal sealed class TestAiTextDrafts : IAiTextDrafts
{
    public List<AiTextDraftRequest> Requests { get; } = [];

    public AiTextDraftResponse Response { get; set; } = new(
        "A short profile. It has a second sentence. It has a third sentence.",
        "A surprising fact is true. It has a second sentence.",
        "Okapi",
        "Okapia johnstoni",
        [],
        true,
        "Couldn't find good scientific sources for this animal, so no draft was written.",
        [],
        null,
        null,
        null,
        null);

    public Task<AiTextDraftResponse> DraftAsync(AiTextDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(request);
        return Task.FromResult(Response);
    }
}