using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Tests;

public class WikimediaSourceUriTests
{
    [Theory]
    [InlineData("https://upload.wikimedia.org/wikipedia/commons/thumb/a/ab/Example.jpg/1280px-Example.jpg",
        "https://upload.wikimedia.org/wikipedia/commons/a/ab/Example.jpg")]
    [InlineData("https://thumb.wikimedia.org/wikipedia/commons/thumb/a/ab/Example.jpg/1280px-Example.jpg",
        "https://upload.wikimedia.org/wikipedia/commons/a/ab/Example.jpg")]
    public void Rewrites_wikimedia_thumbnail_urls_to_the_original_file(string source, string expected)
    {
        Assert.Equal(expected, WikimediaSourceUri.GetOriginal(new Uri(source)).AbsoluteUri);
    }

    [Theory]
    [InlineData("https://upload.wikimedia.org/wikipedia/commons/a/ab/Example.jpg")]
    [InlineData("https://example.com/image.jpg")]
    [InlineData("https://thumb.wikimedia.org/not-a-thumbnail.jpg")]
    public void Leaves_original_and_non_wikimedia_urls_unchanged(string value)
    {
        var source = new Uri(value);

        Assert.Equal(source, WikimediaSourceUri.GetOriginal(source));
    }
}