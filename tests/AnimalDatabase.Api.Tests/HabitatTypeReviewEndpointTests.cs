using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class HabitatTypeReviewEndpointTests
{
    private const string ReviewRoute = "/api/admin/habitat-types/review";

    [Fact]
    public async Task Review_list_requires_the_admin_key_and_returns_only_missing_suggestions()
    {
        var repository = new MemoryHabitatTypeReviewRepository(
            new HabitatTypeReviewAnimal
            {
                Id = 1,
                CommonName = "Tiger",
                ScientificName = "Panthera tigris",
                Habitat = "rainforests, grasslands, savannas, mangrove swamps",
                HabitatTypes = ["tropical rainforest"]
            },
            new HabitatTypeReviewAnimal
            {
                Id = 2,
                CommonName = "Cave animal",
                Habitat = "caves",
                HabitatTypes = ["caves"]
            },
            new HabitatTypeReviewAnimal
            {
                Id = 3,
                CommonName = "Fully tagged",
                Habitat = "urban",
                HabitatTypes = ["forest", "grassland", "savanna", "wetland", "freshwater"]
            });
        using var factory = new ApiFactory(habitatTypeReviewRepository: repository);
        using var client = factory.CreateClient();

        using var anonymous = await client.GetAsync(ReviewRoute);
        using var tester = await SendWithKey(client, HttpMethod.Get, ReviewRoute, ApiFactory.TesterKey);
        using var admin = await SendWithKey(client, HttpMethod.Get, ReviewRoute, ApiFactory.TestKey);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, tester.StatusCode);
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);

        using var document = JsonDocument.Parse(await admin.Content.ReadAsStringAsync());
        var item = Assert.Single(document.RootElement.EnumerateArray());
        Assert.Equal(1, item.GetProperty("id").GetInt32());
        Assert.Equal("Tiger", item.GetProperty("commonName").GetString());
        Assert.Equal("Panthera tigris", item.GetProperty("scientificName").GetString());
        Assert.Equal("rainforests, grasslands, savannas, mangrove swamps", item.GetProperty("habitat").GetString());
        Assert.Equal(["tropical rainforest"], ReadStrings(item, "currentHabitatTypes"));
        Assert.Equal(["grassland", "savanna", "mangroves", "wetland"], ReadStrings(item, "suggestedNewTypes"));
    }

    [Fact]
    public async Task Post_appends_new_types_preserves_existing_order_and_never_changes_habitat_text()
    {
        const string habitatText = "Forest beside a river";
        var animal = new HabitatTypeReviewAnimal
        {
            Id = 7,
            CommonName = "Test animal",
            Habitat = habitatText,
            HabitatTypes = ["forest"]
        };
        var repository = new MemoryHabitatTypeReviewRepository(animal);
        using var factory = new ApiFactory(habitatTypeReviewRepository: repository);
        using var client = factory.CreateClient();
        using var request = AdminRequest(HttpMethod.Post, $"{ReviewRoute}/7", new { habitatTypes = new[] { "freshwater" } });

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(7, document.RootElement.GetProperty("id").GetInt32());
        Assert.Equal(["forest", "freshwater"], ReadStrings(document.RootElement, "habitatTypes"));
        Assert.Equal(habitatText, animal.Habitat);
        Assert.Equal(["forest", "freshwater"], animal.HabitatTypes);
    }

    [Fact]
    public async Task Post_rejects_unknown_duplicate_and_over_limit_additions_without_mutating_existing_types()
    {
        var animal = new HabitatTypeReviewAnimal
        {
            Id = 8,
            CommonName = "Existing animal",
            Habitat = "Forest",
            HabitatTypes = ["forest", "grassland", "savanna", "wetland", "freshwater"]
        };
        var repository = new MemoryHabitatTypeReviewRepository(animal);
        using var factory = new ApiFactory(habitatTypeReviewRepository: repository);
        using var client = factory.CreateClient();

        using var unknown = await SendPost(client, 8, ["not-a-habitat"]);
        using var duplicate = await SendPost(client, 8, ["coast", "coast"]);
        using var overLimit = await SendPost(client, 8, ["coast"]);

        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, overLimit.StatusCode);
        Assert.Equal(["forest", "grassland", "savanna", "wetland", "freshwater"], animal.HabitatTypes);
    }

    [Fact]
    public async Task Post_requires_admin_authorization()
    {
        using var factory = new ApiFactory(habitatTypeReviewRepository: new MemoryHabitatTypeReviewRepository());
        using var client = factory.CreateClient();

        using var anonymous = await client.PostAsJsonAsync($"{ReviewRoute}/1", new { habitatTypes = new[] { "coast" } });
        using var tester = await SendPost(client, 1, ["coast"], ApiFactory.TesterKey);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, tester.StatusCode);
    }

    private static string[] ReadStrings(JsonElement element, string property) =>
        element.GetProperty(property).EnumerateArray().Select(value => value.GetString()!).ToArray();

    private static HttpRequestMessage AdminRequest(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Admin-Key", ApiFactory.TestKey);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private static async Task<HttpResponseMessage> SendWithKey(HttpClient client, HttpMethod method, string path,
        string key)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Admin-Key", key);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendPost(HttpClient client, int id, string[] habitatTypes,
        string key = ApiFactory.TestKey)
    {
        using var request = AdminRequest(HttpMethod.Post, $"{ReviewRoute}/{id}", new { habitatTypes });
        request.Headers.Remove("X-Admin-Key");
        request.Headers.Add("X-Admin-Key", key);
        return await client.SendAsync(request);
    }

    private sealed class MemoryHabitatTypeReviewRepository(params HabitatTypeReviewAnimal[] animals)
        : IHabitatTypeReviewRepository
    {
        public List<HabitatTypeReviewAnimal> Animals { get; } = animals.ToList();

        public Task<IReadOnlyList<HabitatTypeReviewAnimal>> GetHabitatReviewAnimalsAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<HabitatTypeReviewAnimal>>(Animals);

        public Task<HabitatTypeAppendResult> AppendHabitatTypesAsync(int animalId,
            IReadOnlyList<string> habitatTypes, CancellationToken cancellationToken = default)
        {
            var animal = Animals.SingleOrDefault(candidate => candidate.Id == animalId);
            if (animal is null)
            {
                return Task.FromResult(new HabitatTypeAppendResult(HabitatTypeAppendStatus.NotFound, []));
            }

            if (habitatTypes.Any(animal.HabitatTypes.Contains)
                || animal.HabitatTypes.Count + habitatTypes.Count > HabitatTypeCatalog.MaxPerAnimal)
            {
                return Task.FromResult(new HabitatTypeAppendResult(HabitatTypeAppendStatus.Conflict,
                    animal.HabitatTypes.ToList(), "Cannot append these habitat types."));
            }

            animal.HabitatTypes.AddRange(habitatTypes);
            return Task.FromResult(new HabitatTypeAppendResult(HabitatTypeAppendStatus.Added,
                animal.HabitatTypes.ToList()));
        }
    }
}