using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AnimalDatabase.Api.Tests;

public class TrustedDatasetApiStartupTests
{
    [Fact]
    public void Api_starts_without_trusted_dataset_tables_or_runtime_registration()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        Assert.NotNull(client.BaseAddress);
        Assert.DoesNotContain(factory.Services.GetServices<IHostedService>(),
            service => service.GetType().Name.Contains("TraitDataset", StringComparison.Ordinal));
    }
}