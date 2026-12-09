namespace AnimalDatabase.Api.Services;

public sealed class IucnRefreshWorker : BackgroundService
{
    private readonly IucnRefreshQueue _queue;
    private readonly IIucnStatusService _statusService;
    private readonly ILogger<IucnRefreshWorker> _logger;

    public IucnRefreshWorker(IucnRefreshQueue queue, IIucnStatusService statusService,
        ILogger<IucnRefreshWorker> logger)
    {
        _queue = queue;
        _statusService = statusService;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var animalId in _queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                await _statusService.RefreshAnimalAsync(animalId, false, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogWarning("IUCN refresh queue failed for animal {AnimalId} ({ExceptionType})", animalId,
                    exception.GetType().Name);
            }
        }
    }
}