using System.Net;
using System.Text.Json;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AnimalDatabase.Api.Tests;

public class ImageLookupEndpointTests
{
    private const string OpenverseId = "550e8400-e29b-41d4-a716-446655440000";
    private const string WikimediaUrl = "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg";

    [Fact]
    public async Task Lookup_returns_wikimedia_and_openverse_credit_objects()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Okapi.jpg", CommonsImage("Photographer", "CC BY 2.0"));
        handler.Override($"openverse/{OpenverseId}", $$"""
        {
          "url": "http://live.staticflickr.com/photo.jpg",
          "creator": "Openverse Creator",
          "foreign_landing_url": "http://openverse.org/image/{{OpenverseId}}",
          "license": "by-sa",
          "license_version": "4.0",
          "license_url": "http://creativecommons.org/licenses/by-sa/4.0/",
          "width": 1200,
          "height": 800
        }
        """);
        using var factory = CreateFactory(handler);
        var client = factory.CreateClient();

        using var commons = await Lookup(client, WikimediaUrl);
        Assert.Equal(HttpStatusCode.OK, commons.StatusCode);
        using var commonsDocument = JsonDocument.Parse(await commons.Content.ReadAsStringAsync());
        Assert.Equal("Photographer", commonsDocument.RootElement.GetProperty("attribution").GetString());
        Assert.Equal(WikimediaUrl, commonsDocument.RootElement.GetProperty("url").GetString());
        Assert.Equal("https://commons.wikimedia.org/wiki/File:Okapi.jpg",
            commonsDocument.RootElement.GetProperty("sourcePageUrl").GetString());
        Assert.Equal("CC BY 2.0", commonsDocument.RootElement.GetProperty("licenseName").GetString());
        Assert.Equal("https://creativecommons.org/licenses/by/2.0/",
            commonsDocument.RootElement.GetProperty("licenseUrl").GetString());
        Assert.Equal("cc-by-2.0", commonsDocument.RootElement.GetProperty("licenseId").GetString());
        Assert.Equal(1600, commonsDocument.RootElement.GetProperty("width").GetInt32());
        Assert.Equal(1200, commonsDocument.RootElement.GetProperty("height").GetInt32());

        using var openverse = await Lookup(client, $"https://openverse.org/image/{OpenverseId}");
        Assert.Equal(HttpStatusCode.OK, openverse.StatusCode);
        using var openverseDocument = JsonDocument.Parse(await openverse.Content.ReadAsStringAsync());
        Assert.Equal("https://live.staticflickr.com/photo.jpg",
            openverseDocument.RootElement.GetProperty("url").GetString());
        Assert.Equal("Openverse Creator", openverseDocument.RootElement.GetProperty("attribution").GetString());
        Assert.Equal("https://openverse.org/image/" + OpenverseId,
            openverseDocument.RootElement.GetProperty("sourcePageUrl").GetString());
        Assert.Equal("CC BY-SA 4.0", openverseDocument.RootElement.GetProperty("licenseName").GetString());
        Assert.Equal("https://creativecommons.org/licenses/by-sa/4.0/",
            openverseDocument.RootElement.GetProperty("licenseUrl").GetString());
        Assert.Equal("cc-by-sa-4.0", openverseDocument.RootElement.GetProperty("licenseId").GetString());
        Assert.Equal(OpenverseId, openverseDocument.RootElement.GetProperty("openverseId").GetString());
        Assert.Equal(1200, openverseDocument.RootElement.GetProperty("width").GetInt32());
        Assert.Equal(800, openverseDocument.RootElement.GetProperty("height").GetInt32());
    }

    [Fact]
    public async Task Lookup_returns_bad_request_for_no_derivatives_and_random_urls()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Okapi.jpg", CommonsImage("Photographer", "CC BY-ND 4.0"));
        using var factory = CreateFactory(handler);
        var client = factory.CreateClient();

        using var noDerivatives = await Lookup(client, WikimediaUrl);
        Assert.Equal(HttpStatusCode.BadRequest, noDerivatives.StatusCode);
        Assert.Contains(ImageCreditLookup.NoDerivativesMessage,
            await noDerivatives.Content.ReadAsStringAsync());

        using var random = await Lookup(client, "https://images.example.org/photo.jpg");
        Assert.Equal(HttpStatusCode.BadRequest, random.StatusCode);
        Assert.Contains(ImageCreditLookup.UnsupportedSourceMessage,
            await random.Content.ReadAsStringAsync());
    }

    private static ApiFactory CreateFactory(FixtureHttpHandler handler) => new(imageCreditLookup:
        new ImageCreditLookup(new HttpClient(handler) { BaseAddress = new Uri("https://api.openverse.org/") },
            new MediaSettings { AllowedHosts = ["live.staticflickr.com", "upload.wikimedia.org"] }));

    private static Task<HttpResponseMessage> Lookup(HttpClient client, string value)
    {
        var request = new HttpRequestMessage(HttpMethod.Get,
            "/api/images/lookup?url=" + Uri.EscapeDataString(value));
        request.Headers.Add("X-Admin-Key", ApiFactory.TesterKey);
        return client.SendAsync(request);
    }

    private static string CommonsImage(string artist, string licenseName)
    {
        var licenseUrl = licenseName.Contains("ND", StringComparison.OrdinalIgnoreCase)
            ? "https://creativecommons.org/licenses/by-nd/4.0/"
            : "https://creativecommons.org/licenses/by/2.0/";
        return $$"""
        {
          "query": {
            "pages": [{
              "imageinfo": [{
                "descriptionurl": "https://commons.wikimedia.org/wiki/File:Okapi.jpg",
                "width": 1600,
                "height": 1200,
                "extmetadata": {
                  "Artist": { "value": "{{artist}}" },
                  "LicenseShortName": { "value": "{{licenseName}}" },
                  "LicenseUrl": { "value": "{{licenseUrl}}" }
                }
              }]
            }]
          }
        }
        """;
    }
}