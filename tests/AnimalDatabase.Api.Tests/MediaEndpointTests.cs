using System.Net;
using System.Text.Json;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Services.Media;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AnimalDatabase.Api.Tests;

public class MediaEndpointTests
{
    [Fact]
    public async Task Admin_media_endpoints_require_admin_and_return_a_bounded_failure_summary()
    {
        var store = new FakeImageMediaStore
        {
            Summary = new ImageMediaSummary
            {
                Pending = 4,
                Ready = 12,
                Failed = 2,
                TotalBytes = 1200,
                Failures = [new ImageMediaFailure
                {
                    SourceUrl = "https://upload.wikimedia.org/image.jpg",
                    Attempts = 3,
                    LastError = "host rejected the request",
                    AnimalIds = [14, 15]
                }]
            }
        };
        var queue = new FakeMediaQueue();
        using var parent = new ApiFactory(settings: new Dictionary<string, string?>
        {
            ["Media:WorkerEnabled"] = "true"
        });
        using var host = parent.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IImageMediaStore>(store);
            services.AddSingleton<IMediaQueue>(queue);
        }));
        var client = host.CreateClient();
        Assert.DoesNotContain(host.Services.GetServices<IHostedService>(), service => service is ImageMediaWorker);

        using var visitorResponse = await client.GetAsync("/api/admin/media");
        using var testerResponse = await SendAsync(client, HttpMethod.Get, "/api/admin/media", ApiFactory.TesterKey);
        using var wrongKeyResponse = await SendAsync(client, HttpMethod.Get, "/api/admin/media", "invalid-test-key");
        using var adminResponse = await SendAsync(client, HttpMethod.Get, "/api/admin/media", ApiFactory.TestKey);

        Assert.Equal(HttpStatusCode.Unauthorized, visitorResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, testerResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongKeyResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);
        using var summary = JsonDocument.Parse(await adminResponse.Content.ReadAsStringAsync());
        Assert.Equal(4, summary.RootElement.GetProperty("pending").GetInt32());
        Assert.Equal(12, summary.RootElement.GetProperty("ready").GetInt32());
        Assert.Equal(2, summary.RootElement.GetProperty("failed").GetInt32());
        Assert.Equal(1200, summary.RootElement.GetProperty("totalBytes").GetInt64());
        var failure = Assert.Single(summary.RootElement.GetProperty("failures").EnumerateArray());
        Assert.Equal("https://upload.wikimedia.org/image.jpg", failure.GetProperty("sourceUrl").GetString());
        Assert.Equal(3, failure.GetProperty("attempts").GetInt32());
        Assert.Equal("host rejected the request", failure.GetProperty("lastError").GetString());
        Assert.Equal(new[] { 14, 15 }, failure.GetProperty("animalIds").EnumerateArray()
            .Select(value => value.GetInt32()));

        using var retryVisitor = await SendAsync(client, HttpMethod.Post, "/api/admin/media/retry-failed");
        using var retryTester = await SendAsync(client, HttpMethod.Post, "/api/admin/media/retry-failed", ApiFactory.TesterKey);
        using var retryWrongKey = await SendAsync(client, HttpMethod.Post, "/api/admin/media/retry-failed", "invalid-test-key");
        using var retryAdmin = await SendAsync(client, HttpMethod.Post, "/api/admin/media/retry-failed", ApiFactory.TestKey);

        Assert.Equal(HttpStatusCode.Unauthorized, retryVisitor.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, retryTester.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, retryWrongKey.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retryAdmin.StatusCode);
        Assert.Equal(1, store.RetryCalls);
        Assert.Equal(1, queue.Notifications);
        using var retryBody = JsonDocument.Parse(await retryAdmin.Content.ReadAsStringAsync());
        Assert.Equal(7, retryBody.RootElement.GetProperty("requeued").GetInt32());
    }

    [Fact]
    public async Task Media_paths_are_reserved_and_development_serves_local_objects_only()
    {
        using (var testHost = new ApiFactory())
        {
            using var testClient = testHost.CreateClient();
            using var missing = await testClient.GetAsync("/media/absent.webp");
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            var body = await missing.Content.ReadAsStringAsync();
            Assert.DoesNotContain("<html", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("index.html", body, StringComparison.OrdinalIgnoreCase);
        }

        var root = Path.Combine(Path.GetTempPath(), "animal-media-static-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        await File.WriteAllBytesAsync(Path.Combine(root, "sample.webp"), [82, 73, 70, 70, 0, 0, 0, 0, 87, 69, 66, 80]);
        try
        {
            using var developmentHost = new ApiFactory("Development", new()
            {
                ["Media:Local:Root"] = root,
                ["Media:Provider"] = "Local",
                ["Spa:Enabled"] = "false"
            });
            using var developmentClient = developmentHost.CreateClient();
            using var image = await developmentClient.GetAsync("/media/sample.webp");

            Assert.True(image.StatusCode == HttpStatusCode.OK,
                $"Expected a local media response, got {(int)image.StatusCode}: {await image.Content.ReadAsStringAsync()}");
            Assert.Equal("image/webp", image.Content.Headers.ContentType?.MediaType);
            Assert.Equal("public, max-age=31536000, immutable", image.Headers.CacheControl?.ToString());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }


    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path,
        string? key = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (key is not null)
        {
            request.Headers.Add("X-Admin-Key", key);
        }

        return await client.SendAsync(request);
    }

    private sealed class FakeMediaQueue : IMediaQueue
    {
        public int Notifications { get; private set; }
        public void Notify() => Notifications++;
    }

    private sealed class FakeImageMediaStore : IImageMediaStore
    {
        public ImageMediaSummary Summary { get; set; } = new();
        public int RetryCalls { get; private set; }

        public Task SyncAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IReadOnlyList<ImageMediaRecord>> GetOrphansAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ImageMediaRecord>>([]);
        public Task DeleteOrphansAsync(IReadOnlyCollection<int> ids, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IReadOnlyList<ImageMediaRecord>> GetReadyAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ImageMediaRecord>>([]);
        public Task MarkPendingAsync(int id, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IReadOnlyList<ImageMediaRecord>> GetDueAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ImageMediaRecord>>([]);
        public Task MarkReadyAsync(int id, ProcessedImage processed, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task MarkFailureAsync(int id, string error, bool transient, int maxAttempts, TimeSpan? retryAfter,
            int attempts, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<ImageMediaSummary> GetSummaryAsync(CancellationToken cancellationToken) => Task.FromResult(Summary);

        public Task<int> RetryFailedAsync(CancellationToken cancellationToken)
        {
            RetryCalls++;
            return Task.FromResult(7);
        }
    }
}