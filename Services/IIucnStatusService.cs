using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public interface IIucnStatusService
{
    bool TokenConfigured { get; }

    Task EnrichImportAsync(WikipediaImportResult result, CancellationToken cancellationToken = default);

    Task<IucnRefreshResult> RefreshAnimalAsync(int id, bool force, CancellationToken cancellationToken);

    Task<string?> GetCurrentRedListVersionAsync(CancellationToken cancellationToken);
}

public enum IucnRefreshOutcome
{
    Updated,
    StatusChanged,
    Unchanged,
    AlreadyCurrent,
    SkippedDomesticated,
    NoTaxonId,
    NotAssessed,
    Unmapped,
    Failed,
    Unauthorized,
    RateLimited
}

public sealed record IucnRefreshResult(
    IucnRefreshOutcome Outcome,
    string? PreviousStatus = null,
    string? NewStatus = null,
    int? AssessmentYear = null,
    string? ProblemReason = null,
    string? CategoryCode = null,
    bool TaxonIdResolved = false);