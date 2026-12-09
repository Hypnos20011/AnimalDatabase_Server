using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

internal sealed class TestIucnStatusService : IIucnStatusService
{
    public bool TokenConfigured { get; set; }
    public int EnrichCalls { get; private set; }
    public Action<WikipediaImportResult>? Enrich { get; set; }
    public Func<int, bool, CancellationToken, Task<IucnRefreshResult>>? Refresh { get; set; }

    public Task EnrichImportAsync(WikipediaImportResult result, CancellationToken cancellationToken = default)
    {
        EnrichCalls++;
        Enrich?.Invoke(result);
        return Task.CompletedTask;
    }

    public Task<IucnRefreshResult> RefreshAnimalAsync(int id, bool force, CancellationToken cancellationToken) =>
        Refresh?.Invoke(id, force, cancellationToken)
        ?? Task.FromResult(new IucnRefreshResult(IucnRefreshOutcome.Unchanged));

    public Task<string?> GetCurrentRedListVersionAsync(CancellationToken cancellationToken) =>
        Task.FromResult<string?>(null);
}