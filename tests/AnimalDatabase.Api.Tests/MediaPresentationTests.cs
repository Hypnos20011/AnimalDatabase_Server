using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Tests;

public class MediaPresentationTests
{
    [Fact]
    public void Builds_a_responsive_media_object_with_the_960_pixel_fallback()
    {
        var storage = new LocalMediaStorage(new MediaSettings
        {
            Local = new LocalMediaSettings { Root = Path.GetTempPath() }
        });
        const string hash = "0123456789abcdef0123456789abcdef";

        var media = MediaPresentationFactory.Create(hash, "480,960,1600", 1600, 800, storage);

        Assert.NotNull(media);
        Assert.Equal("/media/01/0123456789abcdef0123456789abcdef-960.webp", media.Src);
        Assert.Equal("/media/01/0123456789abcdef0123456789abcdef-480.webp 480w, " +
                     "/media/01/0123456789abcdef0123456789abcdef-960.webp 960w, " +
                     "/media/01/0123456789abcdef0123456789abcdef-1600.webp 1600w", media.Srcset);
        Assert.Equal(1600, media.Width);
        Assert.Equal(800, media.Height);
    }

    [Theory]
    [InlineData(null, "480", 480, 240)]
    [InlineData("0123456789abcdef0123456789abcdef", null, 480, 240)]
    [InlineData("not-a-hash", "480", 480, 240)]
    [InlineData("0123456789abcdef0123456789abcdef", "480,960", 480, 240)]
    [InlineData("0123456789abcdef0123456789abcdef", "bad", 0, 0)]
    public void Omits_invalid_or_incomplete_media_metadata(string? hash, string? widths, int? width, int? height)
    {
        var storage = new LocalMediaStorage(new MediaSettings
        {
            Local = new LocalMediaSettings { Root = Path.GetTempPath() }
        });

        Assert.Null(MediaPresentationFactory.Create(hash, widths, width, height, storage));
    }
}