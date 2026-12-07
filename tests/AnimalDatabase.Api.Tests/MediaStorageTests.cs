using System.Reflection;
using Amazon.S3;
using Amazon.S3.Model;
using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Tests;

public class MediaStorageTests
{
    [Theory]
    [InlineData("/media/", "/media/ab/abcdef-480.webp")]
    [InlineData("/media", "/media/ab/abcdef-480.webp")]
    [InlineData("https://photos.example.com", "https://photos.example.com/ab/abcdef-480.webp")]
    [InlineData("https://photos.example.com/", "https://photos.example.com/ab/abcdef-480.webp")]
    public void Local_storage_builds_normalized_public_urls(string baseUrl, string expected)
    {
        var storage = new LocalMediaStorage(new MediaSettings
        {
            PublicBaseUrl = baseUrl,
            Local = new LocalMediaSettings { Root = Path.GetTempPath() }
        });

        Assert.Equal(expected, storage.GetPublicUrl("ab/abcdef-480.webp"));
    }

    [Fact]
    public async Task Local_storage_writes_atomically_checks_and_deletes_objects()
    {
        var root = Path.Combine(Path.GetTempPath(), "animal-media-" + Guid.NewGuid().ToString("N"));
        var storage = new LocalMediaStorage(new MediaSettings
        {
            Local = new LocalMediaSettings { Root = root }
        });
        const string key = "ab/abcdef-480.webp";
        try
        {
            Assert.False(await storage.ExistsAsync(key, CancellationToken.None));
            await using var content = new MemoryStream([1, 2, 3, 4]);
            await storage.WriteAsync(key, content, content.Length, CancellationToken.None);

            Assert.True(await storage.ExistsAsync(key, CancellationToken.None));
            Assert.Empty(Directory.GetFiles(Path.Combine(root, "ab"), "*.tmp"));
            Assert.Equal("ab/abcdef0123456789abcdef0123456789-480.webp",
                MediaPresentationFactory.ObjectKey("abcdef0123456789abcdef0123456789", 480));

            await storage.DeleteAsync(key, CancellationToken.None);
            Assert.False(await storage.ExistsAsync(key, CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task S3_storage_sends_expected_object_metadata_and_surfaces_put_failures()
    {
        var proxy = DispatchProxy.Create<IAmazonS3, FakeAmazonS3>();
        var fake = (FakeAmazonS3)(object)proxy;
        using var client = new AwsS3ObjectClient(proxy, "animal-photos");
        var storage = new S3MediaStorage(client, "https://photos.example.com/");
        const string key = "ab/abcdef-480.webp";
        await using var content = new MemoryStream([1, 2, 3]);

        await storage.WriteAsync(key, content, content.Length, CancellationToken.None);

        Assert.Equal("https://photos.example.com/ab/abcdef-480.webp", storage.GetPublicUrl(key));
        Assert.NotNull(fake.PutRequest);
        Assert.Equal("animal-photos", fake.PutRequest.BucketName);
        Assert.Equal(key, fake.PutRequest.Key);
        Assert.Equal("image/webp", fake.PutRequest.ContentType);
        Assert.Equal("public, max-age=31536000, immutable", fake.PutRequest.Headers.CacheControl);
        Assert.Equal(3, ((MemoryStream)fake.PutRequest.InputStream).Length);

        Assert.True(await storage.ExistsAsync(key, CancellationToken.None));
        fake.HeadExists = false;
        Assert.False(await storage.ExistsAsync(key, CancellationToken.None));
        await storage.DeleteAsync(key, CancellationToken.None);
        Assert.Equal(key, fake.DeletedKey);

        fake.PutError = new AmazonS3Exception("failed upload");
        await Assert.ThrowsAsync<AmazonS3Exception>(() =>
            storage.WriteAsync(key, new MemoryStream([9]), 1, CancellationToken.None));
    }

    public class FakeAmazonS3 : DispatchProxy
    {
        public PutObjectRequest? PutRequest { get; private set; }
        public bool HeadExists { get; set; }
        public string? DeletedKey { get; private set; }
        public Exception? PutError { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case nameof(IAmazonS3.PutObjectAsync):
                    PutRequest = (PutObjectRequest)args![0]!;
                    if (PutError is not null)
                    {
                        throw PutError;
                    }

                    HeadExists = true;
                    return Task.FromResult(new PutObjectResponse());
                case nameof(IAmazonS3.GetObjectMetadataAsync):
                    if (!HeadExists)
                    {
                        throw new AmazonS3Exception("not found")
                        {
                            StatusCode = System.Net.HttpStatusCode.NotFound,
                            ErrorCode = "NoSuchKey"
                        };
                    }

                    return Task.FromResult(new GetObjectMetadataResponse());
                case nameof(IAmazonS3.DeleteObjectAsync):
                    DeletedKey = ((DeleteObjectRequest)args![0]!).Key;
                    return Task.FromResult(new DeleteObjectResponse());
                case nameof(IDisposable.Dispose):
                    return null;
                default:
                    throw new NotSupportedException(targetMethod?.Name);
            }
        }
    }
}