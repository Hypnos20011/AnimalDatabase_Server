using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Services;

public sealed class IucnTokenWarningHostedService : IHostedService
{
    private readonly ILogger<IucnTokenWarningHostedService> _logger;
    private readonly IucnSettings _settings;

    public IucnTokenWarningHostedService(IOptions<IucnSettings> settings,
        ILogger<IucnTokenWarningHostedService> logger)
    {
        _settings = settings.Value;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_settings.TokenConfigured)
        {
            _logger.LogWarning("IUCN_API_TOKEN is not set; IUCN Red List lookups are disabled");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}