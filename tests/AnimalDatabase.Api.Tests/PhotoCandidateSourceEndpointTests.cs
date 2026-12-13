using System.Net;
using System.Text.Json;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

public class PhotoCandidateSourceEndpointTests
{
    [Fact]
    public async Task Defaults_to_commons_and_dispatches_an_explicit_iNaturalist_source()
    {
        var commons = new RecordingProvider("commons");
        var inaturalist = new RecordingProvider("inaturalist");
        using var factory = new ApiFactory(commonsPhotoCandidates: new RecordingCommonsProvider(commons),
            inaturalistPhotoCandidates: inaturalist);
        using var client = factory.CreateClient();

        using var commonsResponse = await SendAsTester(client,
            "/api/images/commons-candidates?scientificName=Aptenodytes%20forsteri");
        using var inaturalistResponse = await SendAsTester(client,
            "/api/images/commons-candidates?scientificName=Aptenodytes%20forsteri&source=inaturalist");

        Assert.Equal(HttpStatusCode.OK, commonsResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, inaturalistResponse.StatusCode);
        Assert.Equal("commons", await ReadSource(commonsResponse));
        Assert.Equal("inaturalist", await ReadSource(inaturalistResponse));
        Assert.Equal(1, commons.Calls);
        Assert.Equal(1, inaturalist.Calls);
    }

    private static async Task<HttpResponseMessage> SendAsTester(HttpClient client, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TesterKey);
        return await client.SendAsync(request);
    }

    private static async Task<string?> ReadSource(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("source").GetString();
    }

    private sealed class RecordingCommonsProvider(RecordingProvider provider) : ICommonsPhotoCandidates
    {
        public string Source => provider.Source;

        public Task<CommonsPhotoCandidatesResponse> GetAsync(string scientificName, string? cursor, int? animalId,
            Role? viewer, CancellationToken cancellationToken = default) =>
            provider.GetAsync(scientificName, cursor, animalId, viewer, cancellationToken);
    }

    private sealed class RecordingProvider(string source) : IPhotoCandidateProvider
    {
        public string Source { get; } = source;
        public int Calls { get; private set; }

        public Task<CommonsPhotoCandidatesResponse> GetAsync(string scientificName, string? cursor, int? animalId,
            Role? viewer, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new CommonsPhotoCandidatesResponse(null, null, true, Source, 0, 0, [], null,
                new CommonsCandidatesHidden(0, 0)) { Source = Source });
        }
    }
}