using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Services;

public sealed class IucnRequestGate
{
    private readonly IIucnDelay _delay;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _minimumSpacing;
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private DateTimeOffset? _lastRequestAt;

    public IucnRequestGate(IOptions<IucnSettings> settings, IIucnDelay delay, TimeProvider timeProvider)
    {
        _minimumSpacing = TimeSpan.FromMilliseconds(Math.Max(0, settings.Value.DelayBetweenRequestsMs));
        _delay = delay;
        _timeProvider = timeProvider;
    }

    public async ValueTask<IAsyncDisposable> EnterAsync(CancellationToken cancellationToken)
    {
        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            if (_lastRequestAt is { } lastRequestAt)
            {
                var remaining = _minimumSpacing - (_timeProvider.GetUtcNow() - lastRequestAt);
                if (remaining > TimeSpan.Zero)
                {
                    await _delay.DelayAsync(remaining, cancellationToken);
                }
            }

            _lastRequestAt = _timeProvider.GetUtcNow();
            return new RequestLease(_semaphore);
        }
        catch
        {
            _semaphore.Release();
            throw;
        }
    }

    private sealed class RequestLease(SemaphoreSlim semaphore) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            semaphore.Release();
            return ValueTask.CompletedTask;
        }
    }
}