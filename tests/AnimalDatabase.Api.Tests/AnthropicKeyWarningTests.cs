using AnimalDatabase.Api.Services;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Tests;

public class AnthropicKeyWarningTests
{
    [Fact]
    public async Task Missing_key_logs_one_warning_without_exposing_a_value()
    {
        var logger = new TestIucnLogger<AnthropicKeyWarningHostedService>();
        var service = new AnthropicKeyWarningHostedService(
            Options.Create(new AnthropicSettings { ApiKey = "" }), logger);

        await service.StartAsync(CancellationToken.None);

        Assert.Single(logger.Messages);
        Assert.Contains("ANTHROPIC_API_KEY is not set", logger.Messages[0]);
        Assert.DoesNotContain("test-anthropic-key-not-real", string.Join(" ", logger.Messages));
    }

    [Fact]
    public async Task Configured_key_does_not_log_a_warning_or_the_key()
    {
        const string fakeKey = "test-anthropic-key-not-real";
        var logger = new TestIucnLogger<AnthropicKeyWarningHostedService>();
        var service = new AnthropicKeyWarningHostedService(
            Options.Create(new AnthropicSettings { ApiKey = fakeKey }), logger);

        await service.StartAsync(CancellationToken.None);

        Assert.Empty(logger.Messages);
        Assert.DoesNotContain(fakeKey, string.Join(" ", logger.Messages));
    }
}