using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;
using Microsoft.Extensions.Caching.Memory;

namespace AnimalDatabase.Api.Tests;

public class INaturalistPhotoCandidatesTests
{
    [Fact]
    public async Task Searches_research_observations_with_photos_and_filters_licenses_on_the_server()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var handler = new RecordingHandler(_ => SearchResponse);
        using var http = new HttpClient(handler);
        var client = new NaturalistApiClient(http, cache, minimumRequestInterval: TimeSpan.Zero);
        var repository = new FakeAnimalRepository();
        repository.Usage["inaturalist:456"] = new UsedOnAnimal(13, "Forest okapi");
        var provider = new INaturalistPhotoCandidates(client, repository);

        var response = await provider.GetAsync("Aptenodytes forsteri", null, 27, Role.Tester);
        var request = Assert.Single(handler.Requests);
        var query = HttpUtility.ParseQueryString(request.Uri.Query);

        Assert.Equal("api.inaturalist.org", request.Uri.Host);
        Assert.Equal("/v1/observations", request.Uri.AbsolutePath);
        Assert.Equal("Aptenodytes forsteri", query["taxon_name"]);
        Assert.Equal("research", query["quality_grade"]);
        Assert.Equal("true", query["photos"]);
        Assert.Equal("cc0,cc-by,cc-by-sa,cc-by-nc,cc-by-nc-sa", query["photo_license"]);
        Assert.Equal("20", query["per_page"]);
        Assert.Equal("1", query["page"]);
        Assert.Contains("AnimalDatabase", request.UserAgent, StringComparison.Ordinal);
        Assert.Equal("inaturalist", response.Source);
        Assert.Equal(2, response.Candidates.Count);
        Assert.Equal(2, response.Hidden.Licence);
        Assert.Equal(0, response.Hidden.NotPhoto);
        Assert.Null(response.NextCursor);

        var firstPhoto = response.Candidates[0];
        Assert.Equal("https://inaturalist-open-data.s3.amazonaws.com/photos/456/large.jpg", firstPhoto.Url);
        Assert.Equal("https://inaturalist-open-data.s3.amazonaws.com/photos/456/square.jpg", firstPhoto.ThumbnailUrl);
        Assert.Equal("Photographer Name", firstPhoto.Attribution);
        Assert.Equal("https://www.inaturalist.org/observations/123", firstPhoto.SourcePageUrl);
        Assert.Equal("CC BY-NC 4.0", firstPhoto.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by-nc/4.0/", firstPhoto.LicenseUrl);
        Assert.Equal("cc-by-nc-4.0", firstPhoto.LicenseId);
        Assert.Equal(new UsedOnAnimal(13, "Forest okapi"), firstPhoto.UsedOnAnimal);

        await provider.GetAsync("Aptenodytes forsteri", null, 27, Role.Tester);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Save_rechecks_the_observation_and_uses_server_attribution_and_license_metadata()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var handler = new RecordingHandler(_ => ObservationResponse("cc-by-nc-sa"));
        using var http = new HttpClient(handler);
        var inaturalist = new NaturalistApiClient(http, cache, minimumRequestInterval: TimeSpan.Zero);
        using var lookupHttp = new HttpClient(new RecordingHandler(_ => "{}"));
        var lookup = new ImageCreditLookup(lookupHttp,
            new MediaSettings { AllowedHosts = ["inaturalist-open-data.s3.amazonaws.com"] }, inaturalist);

        var images = await lookup.PrepareForSaveAsync(
        [
            new CreateAnimalImageRequest
            {
                Kind = "unspecified",
                Url = "https://inaturalist-open-data.s3.amazonaws.com/photos/456/large.jpg",
                Attribution = "Client supplied credit",
                SourcePageUrl = "https://www.inaturalist.org/observations/123",
                LicenseName = "CC BY 4.0",
                LicenseUrl = "https://creativecommons.org/licenses/by/4.0/",
                FocusX = 45,
                FocusY = 55
            }
        ]);

        var image = Assert.Single(images);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("/v1/observations/123", request.Uri.AbsolutePath);
        Assert.Equal("iNaturalist Photographer", image.Attribution);
        Assert.Equal("https://www.inaturalist.org/observations/123", image.SourcePageUrl);
        Assert.Equal("CC BY-NC-SA 4.0", image.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by-nc-sa/4.0/", image.LicenseUrl);
    }

    [Theory]
    [InlineData("cc-by-nd", "research", true)]
    [InlineData(null, "research", false)]
    [InlineData("cc0", "casual", false)]
    public async Task Save_rejects_nd_unlicensed_and_nonresearch_iNaturalist_photos(
        string? licenseCode, string qualityGrade, bool noDerivatives)
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var handler = new RecordingHandler(_ => ObservationResponse(licenseCode, qualityGrade));
        using var http = new HttpClient(handler);
        var inaturalist = new NaturalistApiClient(http, cache, minimumRequestInterval: TimeSpan.Zero);
        using var lookupHttp = new HttpClient(new RecordingHandler(_ => "{}"));
        var lookup = new ImageCreditLookup(lookupHttp,
            new MediaSettings { AllowedHosts = ["inaturalist-open-data.s3.amazonaws.com"] }, inaturalist);
        var image = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = "https://inaturalist-open-data.s3.amazonaws.com/photos/456/large.jpg",
            SourcePageUrl = "https://www.inaturalist.org/observations/123",
            FocusX = 50,
            FocusY = 50
        };

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() => lookup.PrepareForSaveAsync([image]));

        Assert.Equal(400, error.StatusCode);
        if (noDerivatives)
        {
            Assert.Equal(ImageCreditLookup.NoDerivativesMessage, error.Message);
        }
        else if (qualityGrade != "research")
        {
            Assert.Equal("Only research-grade iNaturalist observation photos can be used.", error.Message);
        }
        else
        {
            Assert.Contains("unknown", error.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string ObservationResponse(string? licenseCode, string qualityGrade = "research") =>
        JsonSerializer.Serialize(new
        {
            id = 123,
            quality_grade = qualityGrade,
            user = new { name = "Observer" },
            photos = new[]
            {
                new
                {
                    id = 456,
                    license_code = licenseCode,
                    url = "https://inaturalist-open-data.s3.amazonaws.com/photos/456/square.jpg",
                    attribution = licenseCode is null
                        ? "all rights reserved"
                        : "(c) iNaturalist Photographer, some rights reserved (CC BY-NC-SA)",
                    original_dimensions = new { width = 1280, height = 960 }
                }
            }
        });

    private const string SearchResponse = """
    {
      "total_results": 3,
      "results": [
        {
          "id": 123,
          "quality_grade": "research",
          "photos": [
            {
              "id": 456,
              "license_code": "cc-by-nc",
              "url": "https://inaturalist-open-data.s3.amazonaws.com/photos/456/square.jpg",
              "attribution": "(c) Photographer Name, some rights reserved (CC BY-NC)",
              "original_dimensions": { "width": 1280, "height": 960 }
            },
            {
              "id": 457,
              "license_code": "cc-by-nc-sa",
              "url": "https://inaturalist-open-data.s3.amazonaws.com/photos/457/square.jpg",
              "attribution": "(c) Second Photographer, all rights reserved (CC BY-NC-SA)",
              "original_dimensions": { "width": 1280, "height": 960 }
            },
            {
              "id": 458,
              "license_code": "cc-by-nd",
              "url": "https://inaturalist-open-data.s3.amazonaws.com/photos/458/square.jpg",
              "attribution": "(c) ND Photographer, some rights reserved (CC BY-ND)"
            },
            {
              "id": 459,
              "license_code": null,
              "url": "https://inaturalist-open-data.s3.amazonaws.com/photos/459/square.jpg",
              "attribution": "all rights reserved"
            }
          ]
        },
        {
          "id": 124,
          "quality_grade": "casual",
          "photos": [
            {
              "id": 460,
              "license_code": "cc0",
              "url": "https://inaturalist-open-data.s3.amazonaws.com/photos/460/square.jpg"
            }
          ]
        }
      ]
    }
    """;

    private sealed class RecordingHandler(Func<HttpRequestMessage, string> responseFactory) : HttpMessageHandler
    {
        public List<RequestSnapshot> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(new RequestSnapshot(request.RequestUri!, request.Headers.UserAgent.ToString()));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseFactory(request), Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed record RequestSnapshot(Uri Uri, string UserAgent);

    private sealed class FakeAnimalRepository : IAnimalRepository
    {
        public Dictionary<string, UsedOnAnimal> Usage { get; } = new(StringComparer.Ordinal);

        public Task<IReadOnlyDictionary<string, UsedOnAnimal>> FindUsedImagesAsync(IReadOnlySet<string> identityKeys,
            Role? viewer, int? excludedAnimalId = null) =>
            Task.FromResult<IReadOnlyDictionary<string, UsedOnAnimal>>(Usage
                .Where(entry => identityKeys.Contains(entry.Key))
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal));

        public Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer) => throw new NotImplementedException();
        public Task<Animal?> GetByIdAsync(int id, Role? viewer) => throw new NotImplementedException();
        public Task<bool> IsVisibleAsync(int id, Role? viewer) => throw new NotImplementedException();
        public Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId) =>
            throw new NotImplementedException();
        public Task<Animal> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images, Role submitter) =>
            throw new NotImplementedException();
        public Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request,
            IReadOnlyList<AnimalImage> images, Role editor) => throw new NotImplementedException();
        public Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<Animal>> GetPendingAsync() => throw new NotImplementedException();
        public Task<AnimalReviewResult> ApproveAsync(int id) => throw new NotImplementedException();
        public Task<AnimalReviewResult> RejectAsync(int id, string? note) => throw new NotImplementedException();
    }
}