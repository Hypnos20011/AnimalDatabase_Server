using Microsoft.Extensions.Logging;

namespace AnimalDatabase.Api.Services;

public sealed class IucnUnauthorizedBreaker
{
    private static readonly TimeSpan OpenDuration = TimeSpan.FromMinutes(60);
    private readonly object _gate = new();
    private readonly ILogger<IucnUnauthorizedBreaker> _logger;
    private readonly TimeProvider _timeProvider;
    private DateTimeOffset? _openUntil;

    public IucnUnauthorizedBreaker(ILogger<IucnUnauthorizedBreaker> logger, TimeProvider timeProvider)
    {
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public bool IsOpen
    {
        get
        {
            lock (_gate)
            {
                return _openUntil is { } openUntil && openUntil > _timeProvider.GetUtcNow();
            }
        }
    }

    public void Open()
    {
        lock (_gate)
        {
            var now = _timeProvider.GetUtcNow();
            if (_openUntil is { } openUntil && openUntil > now)
            {
                return;
            }

            _openUntil = now + OpenDuration;
            _logger.LogWarning("IUCN rejected the configured token; lookups paused");
        }
    }
}