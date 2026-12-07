using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Data;

public interface IImageMediaStore
{
    Task SyncAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<ImageMediaRecord>> GetOrphansAsync(CancellationToken cancellationToken);

    Task DeleteOrphansAsync(IReadOnlyCollection<int> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<ImageMediaRecord>> GetReadyAsync(CancellationToken cancellationToken);

    Task MarkPendingAsync(int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<ImageMediaRecord>> GetDueAsync(CancellationToken cancellationToken);

    Task MarkReadyAsync(int id, ProcessedImage processed, CancellationToken cancellationToken);

    Task MarkFailureAsync(int id, string error, bool transient, int maxAttempts, TimeSpan? retryAfter,
        int attempts, CancellationToken cancellationToken);

    Task<ImageMediaSummary> GetSummaryAsync(CancellationToken cancellationToken);

    Task<int> RetryFailedAsync(CancellationToken cancellationToken);
}