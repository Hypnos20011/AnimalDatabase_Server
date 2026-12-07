using System.Text;
using AnimalDatabase.Api.Services.Media;
using NetVips;

namespace AnimalDatabase.Api.Tests;

public class ImagePipelineTests
{
    [Theory]
    [InlineData(1280, "480,960,1280")]
    [InlineData(1700, "480,960,1600")]
    [InlineData(500, "480")]
    [InlineData(300, "300")]
    public async Task Uses_the_required_width_selection_rule_without_upscaling(int sourceWidth,
        string expectedWidths)
    {
        var root = NewTempRoot();
        var storage = new InMemoryMediaStorage();
        try
        {
            var sourceHeight = Math.Max(1, sourceWidth * 2 / 3);
            var processed = await ConvertAsync(CreateJpeg(sourceWidth, sourceHeight), root,
                new ImagePipeline(new MediaSettings(), storage));

            Assert.Equal(expectedWidths, processed.VariantWidths);
            Assert.All(processed.VariantWidths.Split(',').Select(int.Parse), width => Assert.True(width <= sourceWidth));
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Converts_large_images_to_ordered_webp_variants_with_versioned_content_keys()
    {
        var root = NewTempRoot();
        var settings = new MediaSettings { TempRoot = root };
        var storage = new InMemoryMediaStorage();
        var pipeline = new ImagePipeline(settings, storage);
        var bytes = CreateJpeg(3000, 2000);
        try
        {
            var first = await ConvertAsync(bytes, root, pipeline);
            var second = await ConvertAsync(bytes, root, pipeline);

            Assert.Equal("480,960,1600,2400", first.VariantWidths);
            Assert.Equal(2400, first.Width);
            Assert.Equal(1600, first.Height);
            Assert.Equal(32, first.ContentHash.Length);
            Assert.Equal(first.ContentHash, second.ContentHash);
            Assert.Equal(4, storage.Objects.Count);
            foreach (var width in new[] { 480, 960, 1600, 2400 })
            {
                var key = MediaPresentationFactory.ObjectKey(first.ContentHash, width);
                Assert.True(storage.Objects.ContainsKey(key));
                AssertWebpHasNoMetadata(storage.Objects[key]);
                AssertImageDimensions(storage.Objects[key], width,
                    (int)Math.Round(2000d * width / 3000, MidpointRounding.AwayFromZero));
            }
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Applies_exif_rotation_and_strips_exif_from_the_output()
    {
        var root = NewTempRoot();
        var storage = new InMemoryMediaStorage();
        try
        {
            var bytes = CreateOrientedJpeg(600, 400, 6);
            var inputPath = Path.Combine(root, "oriented.jpg");
            await File.WriteAllBytesAsync(inputPath, bytes);
            using (var header = Image.NewFromFile(inputPath, access: Enums.Access.Sequential))
            {
                Assert.Contains("exif-ifd0-Orientation", header.GetFields());
            }

            var downloaded = new DownloadedImage(inputPath, bytes.Length, new Uri("https://upload.wikimedia.org/image"));
            await using (downloaded)
            {
                var processed = await new ImagePipeline(new MediaSettings(), storage)
                    .ProcessAsync(downloaded, CancellationToken.None);
                Assert.Equal(400, processed.Width);
                Assert.Equal(600, processed.Height);
                Assert.Equal("400", processed.VariantWidths);
                AssertWebpHasNoMetadata(storage.Objects[MediaPresentationFactory.ObjectKey(processed.ContentHash, 400)]);
            }
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Preserves_png_alpha_in_webp_variants()
    {
        var root = NewTempRoot();
        var storage = new InMemoryMediaStorage();
        try
        {
            using var image = Image.Black(1200, 600, bands: 4);
            var bytes = image.PngsaveBuffer();
            var processed = await ConvertAsync(bytes, root, new ImagePipeline(new MediaSettings(), storage), ".png");

            Assert.Equal("480,960,1200", processed.VariantWidths);
            var widest = storage.Objects[MediaPresentationFactory.ObjectKey(processed.ContentHash, 1200)];
            AssertImageBands(widest, 4);
            AssertWebpHasNoMetadata(widest);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Rejects_pixel_and_side_limits_before_conversion_and_bad_files_permanently()
    {
        var root = NewTempRoot();
        try
        {
            var largePath = Path.Combine(root, "large.jpg");
            await File.WriteAllBytesAsync(largePath, CreateJpeg(200, 200));
            await using var large = new DownloadedImage(largePath, new FileInfo(largePath).Length,
                new Uri("https://upload.wikimedia.org/image"));
            var limitException = await Assert.ThrowsAsync<MediaProcessingException>(() =>
                new ImagePipeline(new MediaSettings { MaxPixels = 100 }, new InMemoryMediaStorage())
                    .ProcessAsync(large, CancellationToken.None));
            Assert.False(limitException.Transient);
            Assert.Contains("dimensions", limitException.Message, StringComparison.OrdinalIgnoreCase);

            var sideException = await Assert.ThrowsAsync<MediaProcessingException>(() =>
                new ImagePipeline(new MediaSettings { MaxSide = 100 }, new InMemoryMediaStorage())
                    .ProcessAsync(large, CancellationToken.None));
            Assert.False(sideException.Transient);

            var badPath = Path.Combine(root, "bad.jpg");
            await File.WriteAllBytesAsync(badPath, [1, 2, 3, 4, 5]);
            await using var bad = new DownloadedImage(badPath, 5, new Uri("https://upload.wikimedia.org/image"));
            var decodeException = await Assert.ThrowsAsync<MediaProcessingException>(() =>
                new ImagePipeline(new MediaSettings(), new InMemoryMediaStorage())
                    .ProcessAsync(bad, CancellationToken.None));
            Assert.False(decodeException.Transient);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    private static async Task<ProcessedImage> ConvertAsync(byte[] bytes, string root, ImagePipeline pipeline,
        string extension = ".jpg")
    {
        var inputPath = Path.Combine(root, Guid.NewGuid().ToString("N") + extension);
        await File.WriteAllBytesAsync(inputPath, bytes);
        var downloaded = new DownloadedImage(inputPath, bytes.Length, new Uri("https://upload.wikimedia.org/image"));
        await using (downloaded)
        {
            return await pipeline.ProcessAsync(downloaded, CancellationToken.None);
        }
    }

    private static byte[] CreateJpeg(int width, int height)
    {
        using var image = Image.Black(width, height, bands: 3);
        return image.JpegsaveBuffer(q: 90);
    }

    private static byte[] CreateOrientedJpeg(int width, int height, byte orientation)
    {
        var jpeg = CreateJpeg(width, height);
        byte[] exifSegment =
        [
            0xff, 0xe1, 0x00, 0x22,
            0x45, 0x78, 0x69, 0x66, 0x00, 0x00,
            0x49, 0x49, 0x2a, 0x00, 0x08, 0x00, 0x00, 0x00,
            0x01, 0x00, 0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00,
            orientation, 0x00, 0x00, 0x00, 0x00, 0x00
        ];
        var result = new byte[jpeg.Length + exifSegment.Length];
        jpeg.AsSpan(0, 2).CopyTo(result);
        exifSegment.CopyTo(result, 2);
        jpeg.AsSpan(2).CopyTo(result.AsSpan(2 + exifSegment.Length));
        return result;
    }

    private static void AssertWebpHasNoMetadata(byte[] bytes)
    {
        Assert.Equal("RIFF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("WEBP", Encoding.ASCII.GetString(bytes, 8, 4));
        var chunkNames = new List<string>();
        for (var offset = 12; offset + 8 <= bytes.Length;)
        {
            var name = Encoding.ASCII.GetString(bytes, offset, 4);
            var length = BitConverter.ToUInt32(bytes, offset + 4);
            chunkNames.Add(name);
            offset += 8 + (int)length + ((int)length & 1);
        }

        Assert.DoesNotContain("EXIF", chunkNames);
        Assert.DoesNotContain("XMP ", chunkNames);
        Assert.DoesNotContain("ICCP", chunkNames);
    }

    private static void AssertImageDimensions(byte[] bytes, int expectedWidth, int expectedHeight)
    {
        var path = Path.Combine(Path.GetTempPath(), "animal-webp-" + Guid.NewGuid().ToString("N") + ".webp");
        try
        {
            File.WriteAllBytes(path, bytes);
            using var image = Image.NewFromFile(path, access: Enums.Access.Sequential);
            Assert.Equal(expectedWidth, image.Width);
            Assert.Equal(expectedHeight, image.Height);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static void AssertImageBands(byte[] bytes, int expectedBands)
    {
        var path = Path.Combine(Path.GetTempPath(), "animal-webp-" + Guid.NewGuid().ToString("N") + ".webp");
        try
        {
            File.WriteAllBytes(path, bytes);
            using var image = Image.NewFromFile(path, access: Enums.Access.Sequential);
            Assert.Equal(expectedBands, image.Bands);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static string NewTempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "animal-pipeline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    private sealed class InMemoryMediaStorage : IMediaStorage
    {
        public Dictionary<string, byte[]> Objects { get; } = new(StringComparer.Ordinal);

        public string GetPublicUrl(string objectKey) => "/media/" + objectKey;

        public async Task WriteAsync(string objectKey, Stream content, long contentLength,
            CancellationToken cancellationToken)
        {
            using var memory = new MemoryStream();
            await content.CopyToAsync(memory, cancellationToken);
            Objects[objectKey] = memory.ToArray();
        }

        public Task<bool> ExistsAsync(string objectKey, CancellationToken cancellationToken) =>
            Task.FromResult(Objects.ContainsKey(objectKey));

        public Task DeleteAsync(string objectKey, CancellationToken cancellationToken)
        {
            Objects.Remove(objectKey);
            return Task.CompletedTask;
        }
    }
}