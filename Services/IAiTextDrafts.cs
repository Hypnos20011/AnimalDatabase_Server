using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public interface IAiTextDrafts
{
    Task<AiTextDraftResponse> DraftAsync(AiTextDraftRequest request,
        CancellationToken cancellationToken = default);
}