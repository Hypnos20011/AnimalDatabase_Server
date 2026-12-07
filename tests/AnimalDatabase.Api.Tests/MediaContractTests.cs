using System.Text.Json;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Tests;

public class MediaContractTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Pending_images_serialize_an_explicit_null_media_without_changing_original_fields()
    {
        var image = new AnimalImage
        {
            Id = 7,
            AnimalId = 4,
            Kind = "female",
            Url = "https://upload.wikimedia.org/original.jpg",
            Caption = "Caption",
            Attribution = "Credit",
            SourcePageUrl = "https://en.wikipedia.org/wiki/Example"
        };

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(image, WebJson));
        var json = document.RootElement;

        Assert.Equal(JsonValueKind.Null, json.GetProperty("media").ValueKind);
        Assert.Equal(image.Url, json.GetProperty("url").GetString());
        Assert.Equal(image.Caption, json.GetProperty("caption").GetString());
        Assert.Equal(image.Attribution, json.GetProperty("attribution").GetString());
        Assert.Equal(image.SourcePageUrl, json.GetProperty("sourcePageUrl").GetString());
        Assert.False(json.TryGetProperty("mediaContentHash", out _));
    }

    [Fact]
    public void Ready_image_and_thumbnails_serialize_the_responsive_presentation()
    {
        var storage = new LocalMediaStorage(new MediaSettings
        {
            Local = new LocalMediaSettings { Root = Path.GetTempPath() }
        });
        const string hash = "0123456789abcdef0123456789abcdef";
        var presentation = MediaPresentationFactory.Create(hash, "480,960,1280", 1280, 960, storage)!;
        var animal = new Animal { ThumbnailUrl = "https://upload.wikimedia.org/original.jpg", Thumbnail = presentation };
        var search = new TopSearch { ThumbnailUrl = animal.ThumbnailUrl, Thumbnail = presentation };
        var image = new AnimalImage
        {
            Url = animal.ThumbnailUrl,
            Caption = "Caption",
            Attribution = "Credit",
            SourcePageUrl = "https://en.wikipedia.org/wiki/Example",
            Media = presentation
        };

        using var imageDocument = JsonDocument.Parse(JsonSerializer.Serialize(image, WebJson));
        using var animalDocument = JsonDocument.Parse(JsonSerializer.Serialize(animal, WebJson));
        using var searchDocument = JsonDocument.Parse(JsonSerializer.Serialize(search, WebJson));
        foreach (var json in new[]
                 {
                     imageDocument.RootElement.GetProperty("media"),
                     animalDocument.RootElement.GetProperty("thumbnail"),
                     searchDocument.RootElement.GetProperty("thumbnail")
                 })
        {
            Assert.StartsWith("/media/", json.GetProperty("src").GetString());
            Assert.Equal(1280, json.GetProperty("width").GetInt32());
            Assert.Equal(960, json.GetProperty("height").GetInt32());
            Assert.Equal(
                "/media/01/0123456789abcdef0123456789abcdef-480.webp 480w, " +
                "/media/01/0123456789abcdef0123456789abcdef-960.webp 960w, " +
                "/media/01/0123456789abcdef0123456789abcdef-1280.webp 1280w",
                json.GetProperty("srcset").GetString());
        }

        Assert.Equal("https://upload.wikimedia.org/original.jpg",
            imageDocument.RootElement.GetProperty("url").GetString());
        Assert.Equal("Caption", imageDocument.RootElement.GetProperty("caption").GetString());
        Assert.Equal("Credit", imageDocument.RootElement.GetProperty("attribution").GetString());
        Assert.Equal("https://en.wikipedia.org/wiki/Example",
            imageDocument.RootElement.GetProperty("sourcePageUrl").GetString());
    }

    [Fact]
    public void Public_urls_use_the_configured_absolute_https_prefix_for_all_variants()
    {
        var storage = new LocalMediaStorage(new MediaSettings
        {
            PublicBaseUrl = "https://photos.example.com/",
            Local = new LocalMediaSettings { Root = Path.GetTempPath() }
        });
        const string hash = "0123456789abcdef0123456789abcdef";

        var presentation = MediaPresentationFactory.Create(hash, "480,960", 960, 600, storage)!;

        Assert.StartsWith("https://photos.example.com/", presentation.Src);
        Assert.All(presentation.Srcset.Split(", "), value =>
            Assert.StartsWith("https://photos.example.com/", value));
    }
}