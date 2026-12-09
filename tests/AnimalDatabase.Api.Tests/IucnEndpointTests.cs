using System.Net;
using System.Text.Json;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

public class IucnEndpointTests
{
    [Fact]
    public async Task Admin_backfill_status_requires_an_admin_key()
    {
        using var host = new ApiFactory(iucnBackfill: new TestIucnBackfill(true));
        using var client = host.CreateClient();

        using var noKey = await client.GetAsync("/api/admin/iucn/backfill");
        using var tester = await SendWithKey(client, HttpMethod.Get, "/api/admin/iucn/backfill", ApiFactory.TesterKey);
        using var admin = await SendWithKey(client, HttpMethod.Get, "/api/admin/iucn/backfill", ApiFactory.TestKey);

        Assert.Equal(HttpStatusCode.Unauthorized, noKey.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, tester.StatusCode);
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        var body = await admin.Content.ReadAsStringAsync();
        Assert.Contains("tokenConfigured", body);
        Assert.DoesNotContain("test-iucn-token-not-real", body);
    }

    [Fact]
    public async Task Backfill_start_returns_accepted_then_ok_and_passes_force()
    {
        var backfill = new TestIucnBackfill(true);
        using var host = new ApiFactory(iucnBackfill: backfill);
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Admin-Key", ApiFactory.TestKey);

        using var started = await client.PostAsync("/api/admin/iucn/backfill?force=true", null);
        using var alreadyRunning = await client.PostAsync("/api/admin/iucn/backfill", null);

        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        Assert.Equal(HttpStatusCode.OK, alreadyRunning.StatusCode);
        Assert.Equal(2, backfill.StartCalls);
        Assert.True(backfill.LastForce);
        Assert.Contains("running", await alreadyRunning.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Backfill_start_returns_conflict_when_no_token_is_configured()
    {
        var backfill = new TestIucnBackfill(false);
        using var host = new ApiFactory(iucnBackfill: backfill);
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Admin-Key", ApiFactory.TestKey);

        using var response = await client.PostAsync("/api/admin/iucn/backfill", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(0, backfill.StartCalls);
        Assert.Contains("tokenConfigured\":false", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Citation_is_public_and_uses_the_highest_version_available()
    {
        var store = new FakeIucnBackfillStore { LatestVersion = "2026-2" };
        using var host = new ApiFactory(iucnBackfillStore: store);
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/api/iucn/citation");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("public, max-age=3600", response.Headers.CacheControl!.ToString());
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("2026-2", document.RootElement.GetProperty("redListVersion").GetString());
        Assert.Equal("IUCN 2026. IUCN Red List of Threatened Species. Version 2026-2 <www.iucnredlist.org>",
            document.RootElement.GetProperty("citation").GetString());
        Assert.Equal("2026-2", store.LatestVersion);
    }

    [Fact]
    public async Task Citation_returns_null_values_when_no_red_list_version_is_stored()
    {
        using var host = new ApiFactory(iucnBackfillStore: new FakeIucnBackfillStore());
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/api/iucn/citation");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("redListVersion").ValueKind);
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("citation").ValueKind);
        Assert.Equal("public, max-age=3600", response.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task Token_warning_is_emitted_once_without_revealing_the_token()
    {
        var logger = new TestIucnLogger<IucnTokenWarningHostedService>();
        var service = new IucnTokenWarningHostedService(
            Microsoft.Extensions.Options.Options.Create(new IucnSettings { ApiToken = "" }), logger);

        await service.StartAsync(CancellationToken.None);

        Assert.Single(logger.Messages);
        Assert.DoesNotContain("test-iucn-token-not-real", string.Join(" ", logger.Messages));
        Assert.Contains("IUCN_API_TOKEN is not set", logger.Messages[0]);
    }

    private static Task<HttpResponseMessage> SendWithKey(HttpClient client, HttpMethod method, string uri, string key)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Add("X-Admin-Key", key);
        return client.SendAsync(request);
    }
}