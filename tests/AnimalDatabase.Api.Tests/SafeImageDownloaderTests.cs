using System.Net;
using System.Net.Http.Headers;
using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Tests;

public class SafeImageDownloaderTests
{
    [Theory]
    [InlineData("image/jpeg", new byte[] { 255, 216, 255, 1 })]
    [InlineData("image/png", new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })]
    [InlineData("image/webp", new byte[] { 82, 73, 70, 70, 0, 0, 0, 0, 87, 69, 66, 80 })]
    public async Task Downloads_supported_types_when_the_magic_bytes_match(string contentType, byte[] bytes)
    {
        var root = NewTempRoot();
        var handler = new CallbackHandler((_, _) => Task.FromResult(ImageResponse(bytes, contentType)));
        using var downloader = CreateDownloader(handler, new MediaSettings { TempRoot = root });
        try
        {
            await using var downloaded = await downloader.DownloadAsync(
                new Uri("https://upload.wikimedia.org/image"), CancellationToken.None);

            Assert.Equal(bytes.Length, downloaded.Length);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(downloaded.Path));
            Assert.Equal("AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)",
                Assert.Single(handler.UserAgents));
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Rejects_content_length_over_limit_without_reading_the_body()
    {
        var stream = new TrackingStream(new byte[64]);
        var handler = new CallbackHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(stream)
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            response.Content.Headers.ContentLength = 64;
            return Task.FromResult(response);
        });
        using var downloader = CreateDownloader(handler, new MediaSettings { MaxDownloadBytes = 32 });

        var exception = await Assert.ThrowsAsync<MediaProcessingException>(() => downloader.DownloadAsync(
            new Uri("https://upload.wikimedia.org/image"), CancellationToken.None));

        Assert.False(exception.Transient);
        Assert.Equal(0, stream.ReadCount);
    }

    [Fact]
    public async Task Stops_streaming_when_body_exceeds_limit_without_content_length()
    {
        var root = NewTempRoot();
        var stream = new TrackingStream([255, 216, 255, .. new byte[64]]);
        var handler = new CallbackHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(stream)
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            return Task.FromResult(response);
        });
        using var downloader = CreateDownloader(handler, new MediaSettings { MaxDownloadBytes = 16, TempRoot = root });
        try
        {
            var exception = await Assert.ThrowsAsync<MediaProcessingException>(() => downloader.DownloadAsync(
                new Uri("https://upload.wikimedia.org/image"), CancellationToken.None));

            Assert.False(exception.Transient);
            Assert.True(stream.ReadCount > 0);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Theory]
    [InlineData("text/html", new byte[] { 255, 216, 255, 0 })]
    [InlineData("image/jpeg", new byte[] { 60, 104, 116, 109, 108, 62 })]
    [InlineData("image/png", new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 })]
    public async Task Rejects_wrong_content_type_and_magic_bytes(string contentType, byte[] bytes)
    {
        using var downloader = CreateDownloader(
            new CallbackHandler((_, _) => Task.FromResult(ImageResponse(bytes, contentType))));

        var exception = await Assert.ThrowsAsync<MediaProcessingException>(() => downloader.DownloadAsync(
            new Uri("https://upload.wikimedia.org/image"), CancellationToken.None));

        Assert.False(exception.Transient);
    }

    [Fact]
    public async Task Rejects_a_redirect_to_http_without_sending_the_second_request()
    {
        var handler = new CallbackHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
        {
            Headers = { Location = new Uri("http://upload.wikimedia.org/image") }
        }));
        using var downloader = CreateDownloader(handler);

        await Assert.ThrowsAsync<MediaProcessingException>(() => downloader.DownloadAsync(
            new Uri("https://upload.wikimedia.org/start"), CancellationToken.None));

        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Rejects_a_redirect_to_a_non_allowlisted_host_without_fetching_it()
    {
        var handler = new CallbackHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
        {
            Headers = { Location = new Uri("https://evil.example/image") }
        }));
        using var downloader = CreateDownloader(handler);

        await Assert.ThrowsAsync<MediaProcessingException>(() => downloader.DownloadAsync(
            new Uri("https://upload.wikimedia.org/start"), CancellationToken.None));

        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Follows_at_most_three_redirects()
    {
        var handler = new CallbackHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
        {
            Headers = { Location = new Uri("/next", UriKind.Relative) }
        }));
        using var downloader = CreateDownloader(handler);

        await Assert.ThrowsAsync<MediaProcessingException>(() => downloader.DownloadAsync(
            new Uri("https://upload.wikimedia.org/start"), CancellationToken.None));

        Assert.Equal(4, handler.RequestCount);
    }

    [Fact]
    public async Task Revalidates_each_allowed_redirect_host_and_sends_the_same_user_agent()
    {
        var handler = new CallbackHandler((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath == "/start"
            ? new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("https://upload.wikimedia.org/next") }
            }
            : ImageResponse([255, 216, 255, 1], "image/jpeg")));
        var resolverCalls = 0;
        var root = NewTempRoot();
        using var downloader = new SafeImageDownloader(new MediaSettings
        {
            TempRoot = root,
            DelayBetweenDownloadsSeconds = 0
        }, handler, (_, _) =>
        {
            resolverCalls++;
            return Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") });
        });
        try
        {
            await using var downloaded = await downloader.DownloadAsync(
                new Uri("https://upload.wikimedia.org/start"), CancellationToken.None);

            Assert.Equal(2, resolverCalls);
            Assert.Equal(2, handler.RequestCount);
            Assert.All(handler.UserAgents, value => Assert.Contains("AnimalDatabase/1.0", value));
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.RequestTimeout, true)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.InternalServerError, true)]
    public async Task Classifies_http_failures(HttpStatusCode status, bool transient)
    {
        var handler = new CallbackHandler((_, _) =>
        {
            var response = new HttpResponseMessage(status);
            if (status == HttpStatusCode.TooManyRequests)
            {
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(20));
            }

            return Task.FromResult(response);
        });
        using var downloader = CreateDownloader(handler);

        var exception = await Assert.ThrowsAsync<MediaProcessingException>(() => downloader.DownloadAsync(
            new Uri("https://upload.wikimedia.org/image"), CancellationToken.None));

        Assert.Equal(transient, exception.Transient);
        if (status == HttpStatusCode.TooManyRequests)
        {
            Assert.Equal(TimeSpan.FromSeconds(20), exception.RetryAfter);
        }
    }

    [Fact]
    public async Task Classifies_download_timeouts_as_transient()
    {
        var handler = new CallbackHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var downloader = CreateDownloader(handler, new MediaSettings { DownloadTimeoutSeconds = 1 });

        var exception = await Assert.ThrowsAsync<MediaProcessingException>(() => downloader.DownloadAsync(
            new Uri("https://upload.wikimedia.org/image"), CancellationToken.None));

        Assert.True(exception.Transient);
    }

    private static SafeImageDownloader CreateDownloader(HttpMessageHandler handler, MediaSettings? settings = null)
    {
        settings ??= new MediaSettings { DelayBetweenDownloadsSeconds = 0 };
        return new SafeImageDownloader(settings, handler,
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }));
    }

    private static HttpResponseMessage ImageResponse(byte[] bytes, string contentType)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return response;
    }

    private static string NewTempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "animal-download-" + Guid.NewGuid().ToString("N"));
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

    private sealed class CallbackHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        public List<string> UserAgents { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            UserAgents.Add(request.Headers.UserAgent.ToString());
            return callback(request, cancellationToken);
        }
    }

    private sealed class TrackingStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream _inner = new(bytes);

        public int ReadCount { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => _inner.Position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ReadCount++;
            return _inner.Read(buffer, offset, count);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadCount++;
            return _inner.ReadAsync(buffer, cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count,
            CancellationToken cancellationToken)
        {
            ReadCount++;
            return _inner.ReadAsync(buffer, offset, count, cancellationToken);
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}