using System.Net;
using System.Net.Http.Json;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

public class ImageLicenseBackfillEndpointTests
{
    [Fact]
    public async Task Admin_can_read_counts_and_start_only_one_backfill_run()
    {
        var backfill = new FakeBackfill();
        using var factory = new ApiFactory(imageLicenseBackfill: backfill);
        var client = factory.CreateClient();

        using var getRequest = AdminRequest(HttpMethod.Get);
        using var current = await client.SendAsync(getRequest);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        var currentStatus = await current.Content.ReadFromJsonAsync<ImageLicenseBackfillStatus>();
        Assert.NotNull(currentStatus);
        Assert.Equal("running", currentStatus.Status);
        Assert.Equal(12, currentStatus.Examined);
        Assert.Equal(6, currentStatus.Filled);
        Assert.Equal(1, currentStatus.AlreadyHadLicense);
        Assert.Equal(2, currentStatus.NotWikimedia);
        Assert.Equal(1, currentStatus.NotFound);
        Assert.Equal(2, currentStatus.Failed);
        Assert.Equal(1, currentStatus.NdExisting);
        Assert.Equal(8, currentStatus.Remaining);

        using var firstStart = await client.SendAsync(AdminRequest(HttpMethod.Post));
        using var secondStart = await client.SendAsync(AdminRequest(HttpMethod.Post));

        Assert.Equal(HttpStatusCode.Accepted, firstStart.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondStart.StatusCode);
        Assert.Equal(2, backfill.StartRequests);
    }

    private static HttpRequestMessage AdminRequest(HttpMethod method)
    {
        var request = new HttpRequestMessage(method, "/api/admin/image-licenses/backfill");
        request.Headers.Add("X-Admin-Key", ApiFactory.TestKey);
        return request;
    }

    private sealed class FakeBackfill : IImageLicenseBackfill
    {
        public int StartRequests { get; private set; }

        public bool TryStart() => ++StartRequests == 1;

        public Task<ImageLicenseBackfillStatus> GetStatusAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new ImageLicenseBackfillStatus
            {
                Status = "running",
                Examined = 12,
                Filled = 6,
                AlreadyHadLicense = 1,
                NotWikimedia = 2,
                NotFound = 1,
                Failed = 2,
                NdExisting = 1,
                Remaining = 8
            });
    }
}