using System.Net;
using System.Text.Json;
using AnimalDatabase.Api.Controllers;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AnimalDatabase.Api.Tests;

public class StatsControllerTests
{
    private sealed class FakeStatsRepository : IStatsRepository
    {
        public CancellationToken? CancellationTokenReceived { get; private set; }
        public AnimalStats Result { get; } = new()
        {
            TotalAnimals = 3,
            AnimalsMissingRangeAreas = 1,
            ByClass = new() { ["mammal"] = 2, ["unknown"] = 1 },
            ByIucnStatus = new() { ["endangered"] = 1, ["unknown"] = 2 },
            ByHabitatType = new() { ["deep sea"] = 1, ["forest"] = 1, ["unknown"] = 1 }
        };

        public Task<AnimalStats> GetStatsAsync(CancellationToken cancellationToken = default)
        {
            CancellationTokenReceived = cancellationToken;
            return Task.FromResult(Result);
        }
    }

    [Fact]
    public async Task Get_returns_the_stats_from_the_repository()
    {
        var repository = new FakeStatsRepository();
        var controller = new StatsController(repository);

        var response = await controller.Get();

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        Assert.Same(repository.Result, ok.Value);
    }

    [Fact]
    public async Task Get_forwards_the_request_cancellation_token()
    {
        using var cancellationSource = new CancellationTokenSource();
        var repository = new FakeStatsRepository();
        var controller = new StatsController(repository)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { RequestAborted = cancellationSource.Token }
            }
        };

        await controller.Get();

        Assert.Equal(cancellationSource.Token, repository.CancellationTokenReceived);
    }

    [Fact]
    public async Task Habitat_type_counts_can_exceed_the_total_animal_count()
    {
        var repository = new FakeStatsRepository();
        repository.Result.TotalAnimals = 2;
        repository.Result.ByHabitatType = new() { ["ocean"] = 2, ["forest"] = 2 };
        var controller = new StatsController(repository);

        var response = await controller.Get();

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var stats = Assert.IsType<AnimalStats>(ok.Value);
        Assert.Equal(2, stats.TotalAnimals);
        Assert.Equal(4, stats.ByHabitatType.Values.Sum());
    }

    [Fact]
    public async Task Stats_endpoint_sends_every_number_as_json()
    {
        using var factory = new ApiFactory().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddSingleton<IStatsRepository, FakeStatsRepository>()));
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/stats");
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);

        using var response = await client.SendAsync(request);

        await AssertStatsJson(response);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("wrong-key")]
    public async Task Stats_endpoint_requires_a_valid_key(string? key)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/stats");
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation(AdminKey.HeaderName, key);
        }

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Stats_endpoint_allows_tester_key()
    {
        using var factory = new ApiFactory().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddSingleton<IStatsRepository, FakeStatsRepository>()));
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/stats");
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TesterKey);

        using var response = await client.SendAsync(request);

        await AssertStatsJson(response);
    }

    private static async Task AssertStatsJson(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal(3, root.GetProperty("totalAnimals").GetInt32());
        Assert.Equal(1, root.GetProperty("animalsMissingRangeAreas").GetInt32());
        Assert.False(root.TryGetProperty("domesticatedAnimals", out _));
        Assert.Equal(2, root.GetProperty("byClass").GetProperty("mammal").GetInt32());
        Assert.Equal(1, root.GetProperty("byClass").GetProperty("unknown").GetInt32());
        Assert.Equal(1, root.GetProperty("byIucnStatus").GetProperty("endangered").GetInt32());
        Assert.Equal(2, root.GetProperty("byIucnStatus").GetProperty("unknown").GetInt32());
        var habitats = root.GetProperty("byHabitatType");
        Assert.Equal(1, habitats.GetProperty("deep sea").GetInt32());
        Assert.Equal(1, habitats.GetProperty("forest").GetInt32());
        Assert.Equal(1, habitats.GetProperty("unknown").GetInt32());
    }

    [Fact]
    public void Stats_repository_is_registered()
    {
        using var factory = new ApiFactory();

        var repository = factory.Services.GetRequiredService<IStatsRepository>();

        Assert.IsType<StatsRepository>(repository);
    }

    [Fact]
    public async Task Canceled_token_reaches_the_database_command()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:AnimalDatabase"] = "Server=127.0.0.1;Port=3306;Database=animals;User ID=test"
        }).Build();
        var repository = new StatsRepository(configuration);
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.GetStatsAsync(cancellationSource.Token));
    }
}