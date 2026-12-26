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
        Assert.Equal("https://inaturalist-open-data.s3.amazonaws.com/photos/456/medium.jpg", firstPhoto.ThumbnailUrl);
        Assert.Equal("14 Mar 2025 · Serengeti National Park, Tanzania", firstPhoto.Title);
        Assert.Equal("Photographer Name", firstPhoto.Attribution);
        Assert.Equal("https://www.inaturalist.org/observations/123", firstPhoto.SourcePageUrl);
        Assert.Equal("CC BY-NC 4.0", firstPhoto.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by-nc/4.0/", firstPhoto.LicenseUrl);
        Assert.Equal("cc-by-nc-4.0", firstPhoto.LicenseId);
        Assert.Equal(new UsedOnAnimal(13, "Forest okapi"), firstPhoto.UsedOnAnimal);

        await provider.GetAsync("Aptenodytes forsteri", null, 27, Role.Tester);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("2025-03-14", "Serengeti National Park, Tanzania", "14 Mar 2025 · Serengeti National Park, Tanzania")]
    [InlineData("2025-03-14", null, "14 Mar 2025")]
    [InlineData(null, "Olduvai Gorge", "Olduvai Gorge")]
    [InlineData(null, null, "iNaturalist observation 123")]
    [InlineData("not-a-date", "Olduvai Gorge", "Olduvai Gorge")]
    public async Task Search_uses_available_observation_date_and_place_in_candidate_title(
        string? observedOn, string? placeGuess, string expectedTitle)
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var handler = new RecordingHandler(_ => SearchResponseWithObservationMetadata(observedOn, placeGuess));
        using var http = new HttpClient(handler);
        var client = new NaturalistApiClient(http, cache, minimumRequestInterval: TimeSpan.Zero);
        var provider = new INaturalistPhotoCandidates(client, new FakeAnimalRepository());

        var response = await provider.GetAsync("Phacochoerus africanus", null, null, Role.Tester);

        Assert.Equal(expectedTitle, Assert.Single(response.Candidates).Title);
    }

    [Fact]
    public async Task Save_reads_real_observation_wrapper_and_uses_server_attribution_and_license_metadata()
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

    [Fact]
    public async Task Save_reports_not_found_when_observation_results_are_empty()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var handler = new RecordingHandler(_ => """
        { "total_results": 0, "page": 1, "per_page": 1, "results": [] }
        """);
        using var http = new HttpClient(handler);
        var inaturalist = new NaturalistApiClient(http, cache, minimumRequestInterval: TimeSpan.Zero);
        using var lookupHttp = new HttpClient(new RecordingHandler(_ => "{}"));
        var lookup = new ImageCreditLookup(lookupHttp,
            new MediaSettings { AllowedHosts = ["inaturalist-open-data.s3.amazonaws.com"] }, inaturalist);

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() => lookup.PrepareForSaveAsync(
        [
            new CreateAnimalImageRequest
            {
                Kind = "unspecified",
                Url = "https://inaturalist-open-data.s3.amazonaws.com/photos/456/large.jpg",
                Attribution = "iNaturalist Photographer",
                SourcePageUrl = "https://www.inaturalist.org/observations/123"
            }
        ]));

        Assert.Equal(404, error.StatusCode);
        Assert.Contains("Couldn't find iNaturalist observation 123.", error.Message);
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
            Attribution = "iNaturalist Photographer",
            SourcePageUrl = "https://www.inaturalist.org/observations/123",
            FocusX = 50,
            FocusY = 50
        };

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() => lookup.PrepareForSaveAsync([image]));

        Assert.Equal(400, error.StatusCode);
        Assert.Contains("Photo 1", error.Message);
        Assert.Contains("iNaturalist observation 123", error.Message);
        Assert.Contains("photo 456", error.Message);
        Assert.Contains("by iNaturalist Photographer", error.Message);
        if (noDerivatives)
        {
            Assert.EndsWith(ImageCreditLookup.NoDerivativesMessage, error.Message);
        }
        else if (qualityGrade != "research")
        {
            Assert.EndsWith("Only research-grade iNaturalist observation photos can be used.", error.Message);
        }
        else
        {
            Assert.EndsWith("unknown) can't be used. Allowed are CC0, Public domain, CC BY, CC BY-SA, CC BY-NC or CC BY-NC-SA.",
                error.Message);
        }
    }

    private static string ObservationResponse(string? licenseCode, string qualityGrade = "research") =>
        JsonSerializer.Serialize(new
        {
            total_results = 1,
            page = 1,
            per_page = 1,
            results = new[]
            {
                new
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
                }
            }
        });

    private static string SearchResponseWithObservationMetadata(string? observedOn, string? placeGuess) =>
        JsonSerializer.Serialize(new
        {
            total_results = 1,
            results = new[]
            {
                new
                {
                    id = 123,
                    quality_grade = "research",
                    observed_on = observedOn,
                    place_guess = placeGuess,
                    photos = new[]
                    {
                        new
                        {
                            id = 456,
                            license_code = "cc-by",
                            url = "https://inaturalist-open-data.s3.amazonaws.com/photos/456/square.jpg",
                            attribution = "(c) Photographer Name, some rights reserved (CC BY)"
                        }
                    }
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
          "observed_on": "2025-03-14",
          "place_guess": "Serengeti National Park, Tanzania",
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
            Role? viewer, int? excludedAnimalId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, UsedOnAnimal>>(Usage
                .Where(entry => identityKeys.Contains(entry.Key))
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal));

        public Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<PagedResult<Animal>> GetPageAsync(Role? viewer, int page, int pageSize,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Animal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<string>> GetEndemicPlacesAsync(CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer,
            CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId,
            CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<AnimalCreateResult> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role submitter, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request,
            IReadOnlyList<AnimalImage> images, Role editor, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly,
            CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<Animal>> GetPendingAsync(CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<PagedResult<Animal>> GetPendingPageAsync(int page, int pageSize,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<AnimalReviewResult> RejectAsync(int id, string? note,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }
}