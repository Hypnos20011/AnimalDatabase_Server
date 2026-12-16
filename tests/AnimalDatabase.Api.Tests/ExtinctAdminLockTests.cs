using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnimalDatabase.Api.Security;

namespace AnimalDatabase.Api.Tests;

public class ExtinctAdminLockTests
{
    [Theory]
    [InlineData("GET", "/api/extinct")]
    [InlineData("GET", "/api/extinct/1")]
    [InlineData("GET", "/api/extinct/1/images")]
    [InlineData("GET", "/api/extinct/form-options")]
    [InlineData("GET", "/api/extinct/check")]
    [InlineData("GET", "/api/extinct/import/wikipedia")]
    [InlineData("GET", "/api/extinct/suggestions")]
    [InlineData("GET", "/api/extinct/review")]
    [InlineData("POST", "/api/extinct/review/1/approve")]
    [InlineData("POST", "/api/extinct/ai/text-draft")]
    public async Task Locked_extinct_routes_require_the_admin_key(string method, string path)
    {
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "true" });
        var client = factory.CreateClient();

        using var anonymous = await SendAsync(client, method, path);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal("no-store", anonymous.Headers.CacheControl?.ToString());

        using var tester = await SendAsync(client, method, path, ApiFactory.TesterKey);
        Assert.Equal(HttpStatusCode.Forbidden, tester.StatusCode);
        Assert.Equal("Admin access is required.", await tester.Content.ReadAsStringAsync());
        Assert.Equal("no-store", tester.Headers.CacheControl?.ToString());

        using var admin = await SendAsync(client, method, path, ApiFactory.TestKey);
        Assert.NotEqual(HttpStatusCode.Unauthorized, admin.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, admin.StatusCode);
        Assert.Equal("no-store", admin.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Missing_lock_setting_defaults_to_locked_and_access_endpoint_is_public()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/extinct-access");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(document.RootElement.GetProperty("adminOnly").GetBoolean());
        Assert.False(document.RootElement.GetProperty("allowed").GetBoolean());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("true", null, true, false)]
    [InlineData("true", ApiFactory.TesterKey, true, false)]
    [InlineData("true", ApiFactory.TestKey, true, true)]
    [InlineData("false", null, false, true)]
    [InlineData("false", ApiFactory.TesterKey, false, true)]
    [InlineData("false", ApiFactory.TestKey, false, true)]
    public async Task Access_endpoint_reports_lock_and_admin_authorization(string adminOnly, string? key,
        bool expectedAdminOnly, bool expectedAllowed)
    {
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = adminOnly });
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/extinct-access");
        if (key is not null)
        {
            request.Headers.Add(AdminKey.HeaderName, key);
        }

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expectedAdminOnly, document.RootElement.GetProperty("adminOnly").GetBoolean());
        Assert.Equal(expectedAllowed, document.RootElement.GetProperty("allowed").GetBoolean());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Locked_responses_override_public_form_options_cache_header()
    {
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "true" });
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/extinct/form-options");
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Lock_off_preserves_public_reads_and_endpoint_role_checks()
    {
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" });
        var client = factory.CreateClient();

        using var options = await client.GetAsync("/api/extinct/form-options");
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        Assert.Equal("public, max-age=3600", options.Headers.CacheControl?.ToString());

        using var anonymousCheck = await client.GetAsync("/api/extinct/check");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousCheck.StatusCode);

        using var testerRequest = new HttpRequestMessage(HttpMethod.Get, "/api/extinct/check");
        testerRequest.Headers.Add(AdminKey.HeaderName, ApiFactory.TesterKey);
        using var testerCheck = await client.SendAsync(testerRequest);
        Assert.Equal(HttpStatusCode.BadRequest, testerCheck.StatusCode);
    }

    [Fact]
    public async Task Locked_routes_return_service_unavailable_without_a_configured_admin_key()
    {
        using var factory = new ApiFactory(settings: new()
        {
            ["Extinct:AdminOnly"] = "true",
            [AdminKey.ConfigurationKey] = ""
        });
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/extinct");
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string path,
        string? key = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { });
        }

        if (key is not null)
        {
            request.Headers.Add(AdminKey.HeaderName, key);
        }

        return await client.SendAsync(request);
    }
}