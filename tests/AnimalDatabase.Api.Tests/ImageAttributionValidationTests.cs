using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnimalDatabase.Api.Models;
using Xunit;

namespace AnimalDatabase.Api.Tests;

public class ImageAttributionValidationTests
{
    private static List<ValidationResult> ValidateImage(
        string? sourcePageUrl,
        string? attribution = null,
        string imageUrl = "https://upload.wikimedia.org/wikipedia/commons/9/9f/Okapia_johnstoni_17zz.jpg")
    {
        var request = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = imageUrl,
            Attribution = attribution,
            SourcePageUrl = sourcePageUrl
        };
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), results, true);
        return results;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://commons.wikimedia.org/wiki/File:Okapia_johnstoni_17zz.jpg")]
    public void Https_or_missing_source_page_is_accepted(string? sourcePageUrl)
    {
        Assert.Empty(ValidateImage(sourcePageUrl, "Charles J. Sharp"));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/okapi")]
    [InlineData("commons")]
    public void Invalid_source_page_links_are_rejected(string sourcePageUrl)
    {
        var results = ValidateImage(sourcePageUrl);
        Assert.NotEmpty(results);
        Assert.All(results, r => Assert.Contains(nameof(CreateAnimalImageRequest.SourcePageUrl), r.MemberNames));
    }

    [Fact]
    public void Http_source_page_is_accepted_for_https_normalization()
    {
        Assert.Empty(ValidateImage("http://commons.wikimedia.org/wiki/File:Okapi.jpg"));
    }

    [Fact]
    public void Https_image_url_is_accepted()
    {
        Assert.Empty(ValidateImage(null, imageUrl: "https://upload.wikimedia.org/image.jpg"));
    }

    [Theory]
    [InlineData("550e8400-e29b-41d4-a716-446655440000")]
    [InlineData("https://openverse.org/image/550e8400-e29b-41d4-a716-446655440000")]
    public void Openverse_ids_and_pages_are_accepted_as_image_references(string imageUrl)
    {
        Assert.Empty(ValidateImage(null, imageUrl: imageUrl));
    }

    [Theory]
    [InlineData("http://upload.wikimedia.org/image.jpg")]
    [InlineData("ftp://upload.wikimedia.org/image.jpg")]
    [InlineData("upload.wikimedia.org/image.jpg")]
    public void Non_https_image_url_is_rejected(string imageUrl)
    {
        var results = ValidateImage(null, imageUrl: imageUrl);
        Assert.NotEmpty(results);
        Assert.All(results, r => Assert.Contains(nameof(CreateAnimalImageRequest.Url), r.MemberNames));
    }

    [Fact]
    public void Too_long_attribution_is_rejected()
    {
        Assert.NotEmpty(ValidateImage(null, new string('a', 501)));
    }

    [Fact]
    public void Attribution_fields_survive_a_json_round_trip()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var image = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = "https://upload.wikimedia.org/wikipedia/commons/9/9f/Okapia_johnstoni_17zz.jpg",
            Attribution = "Charles J. Sharp / CC BY-SA 4.0",
            SourcePageUrl = "https://commons.wikimedia.org/wiki/File:Okapia_johnstoni_17zz.jpg"
        };
        var json = JsonSerializer.Serialize(image, options);
        Assert.Contains("\"attribution\":\"Charles J. Sharp / CC BY-SA 4.0\"", json);
        Assert.Contains("\"sourcePageUrl\":\"https://commons.wikimedia.org/wiki/File:Okapia_johnstoni_17zz.jpg\"", json);
        var back = JsonSerializer.Deserialize<CreateAnimalImageRequest>(json, options)!;
        Assert.Equal(image.Attribution, back.Attribution);
        Assert.Equal(image.SourcePageUrl, back.SourcePageUrl);
    }

    private static HttpRequestMessage Send(
        HttpMethod method,
        string url,
        string imageUrl = "https://upload.wikimedia.org/wikipedia/commons/9/9f/Okapia_johnstoni_17zz.jpg",
        string sourcePageUrl = "javascript:alert(1)")
    {
        var body = new
        {
            commonName = "Okapi",
            images = new[]
            {
                new
                {
                    kind = "unspecified",
                    url = imageUrl,
                    sourcePageUrl
                }
            }
        };
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-Admin-Key", ApiFactory.TestKey);
        return request;
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Api_rejects_invalid_image_source_page_on_create_and_update(string method)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var url = method == "POST" ? "/api/animals" : "/api/animals/1";

        using var response = await client.SendAsync(Send(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("SourcePageUrl", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Api_rejects_non_https_image_url_on_create_and_update(string method)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var url = method == "POST" ? "/api/animals" : "/api/animals/1";

        using var response = await client.SendAsync(Send(
            new HttpMethod(method),
            url,
            "http://upload.wikimedia.org/image.jpg",
            "https://commons.wikimedia.org/wiki/File:Okapi.jpg"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Url", await response.Content.ReadAsStringAsync());
    }
}