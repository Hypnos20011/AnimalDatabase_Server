using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Services;

public sealed class AnthropicKeyWarningHostedService : IHostedService
{
    private readonly ILogger<AnthropicKeyWarningHostedService> _logger;
    private readonly AnthropicSettings _settings;

    public AnthropicKeyWarningHostedService(IOptions<AnthropicSettings> settings,
        ILogger<AnthropicKeyWarningHostedService> logger)
    {
        _settings = settings.Value;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_settings.KeyConfigured)
        {
            _logger.LogWarning("ANTHROPIC_API_KEY is not set; AI text drafts are disabled");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}