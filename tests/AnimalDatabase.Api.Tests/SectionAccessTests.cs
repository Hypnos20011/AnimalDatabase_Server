using System.Net;
using System.Text.Json;
using AnimalDatabase.Api.Security;

namespace AnimalDatabase.Api.Tests;

public sealed class SectionAccessTests : IDisposable
{
    private const string MainMarker = "<app-root>main-index</app-root>";
    private const string GameMarker = "<app-root>game-index</app-root>";
    private const string ExtinctMarker = "<app-root>extinct-index</app-root>";
    private const string GameScript = "main-GAME12345.js";
    private const string ExtinctScript = "main-EXTINCT123.js";
    private readonly string _root;

    public SectionAccessTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "adb-section-access-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "index.html"), MainMarker);
        var game = Path.Combine(_root, "game");
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "index.html"), GameMarker);
        File.WriteAllText(Path.Combine(game, GameScript), "console.log('game');");
        var extinct = Path.Combine(_root, "extinct");
        Directory.CreateDirectory(extinct);
        File.WriteAllText(Path.Combine(extinct, "index.html"), ExtinctMarker);
        File.WriteAllText(Path.Combine(extinct, ExtinctScript), "console.log('extinct');");
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData("/game")]
    [InlineData("/game/")]
    [InlineData("/game/main-GAME12345.js")]
    [InlineData("/extinct")]
    [InlineData("/extinct/")]
    [InlineData("/extinct/12")]
    [InlineData("/extinct/main-EXTINCT123.js")]
    public async Task Locked_section_files_require_an_admin_cookie_or_key(string path)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);
        using var anonymous = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        AssertPrivateNoStore(anonymous);
        var body = await anonymous.Content.ReadAsStringAsync();
        Assert.DoesNotContain(GameMarker, body);
        Assert.DoesNotContain(ExtinctMarker, body);
    }

    [Theory]
    [InlineData("/game/", "/admin?returnUrl=%2Fgame%2F")]
    [InlineData("/extinct/", "/admin?returnUrl=%2Fextinct%2F")]
    [InlineData("/extinct/12", "/admin?returnUrl=%2Fextinct%2F")]
    public async Task Locked_browser_navigation_returns_the_section_login_page(string path, string returnUrl)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd("text/html");

        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(returnUrl, body);
        Assert.Contains("only available to the administrator", body);
        Assert.DoesNotContain("<script", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<style", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Locked_asset_and_head_requests_do_not_return_the_navigation_page()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);
        using var assetRequest = new HttpRequestMessage(HttpMethod.Get, "/game/" + GameScript);
        assetRequest.Headers.Accept.ParseAdd("text/html");
        using var assetResponse = await client.SendAsync(assetRequest);
        using var headRequest = new HttpRequestMessage(HttpMethod.Head, "/game/");
        using var headResponse = await client.SendAsync(headRequest);
        using var postResponse = await client.PostAsync("/extinct/", null);

        Assert.Equal(HttpStatusCode.Unauthorized, assetResponse.StatusCode);
        Assert.DoesNotContain("returnUrl", await assetResponse.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, headResponse.StatusCode);
        Assert.Empty(await headResponse.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, postResponse.StatusCode);
    }

    [Fact]
    public async Task Admin_key_and_section_cookie_open_only_their_section_and_set_private_no_store()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);
        var gameCookie = await CreateCookieAsync(client, "/api/game-access", "animaldatabase.game-access");
        var extinctCookie = await CreateCookieAsync(client, "/api/extinct-access", "animaldatabase.extinct-access");

        using var gameWithCookie = await SendWithCookieAsync(client, "/game/", "animaldatabase.game-access", gameCookie);
        using var extinctWithCookie = await SendWithCookieAsync(client, "/extinct/", "animaldatabase.extinct-access", extinctCookie);
        using var gameWithKey = await SendWithKeyAsync(client, "/game/" + GameScript, ApiFactory.TestKey);
        using var extinctWithKey = await SendWithKeyAsync(client, "/extinct/" + ExtinctScript, ApiFactory.TestKey);
        using var tester = await SendWithKeyAsync(client, "/game/", ApiFactory.TesterKey);

        Assert.Equal(HttpStatusCode.OK, gameWithCookie.StatusCode);
        Assert.Contains(GameMarker, await gameWithCookie.Content.ReadAsStringAsync());
        AssertPrivateNoStore(gameWithCookie);
        Assert.Equal(HttpStatusCode.OK, extinctWithCookie.StatusCode);
        Assert.Contains(ExtinctMarker, await extinctWithCookie.Content.ReadAsStringAsync());
        AssertPrivateNoStore(extinctWithCookie);
        Assert.Equal(HttpStatusCode.OK, gameWithKey.StatusCode);
        AssertPrivateNoStore(gameWithKey);
        Assert.Equal(HttpStatusCode.OK, extinctWithKey.StatusCode);
        AssertPrivateNoStore(extinctWithKey);
        Assert.Equal(HttpStatusCode.Unauthorized, tester.StatusCode);
    }

    [Fact]
    public async Task Cookies_are_section_bound_and_expired_or_tampered_tokens_are_rejected()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);
        var gameCookie = await CreateCookieAsync(client, "/api/game-access", "animaldatabase.game-access");
        var extinctCookie = await CreateCookieAsync(client, "/api/extinct-access", "animaldatabase.extinct-access");
        var expired = SectionAccessCookie.CreateToken(ApiFactory.TestKey, "game",
            DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds());
        var signatureStart = gameCookie.IndexOf('.') + 1;
        var tamperedChars = gameCookie.ToCharArray();
        tamperedChars[signatureStart] = tamperedChars[signatureStart] == 'A' ? 'B' : 'A';
        var tampered = new string(tamperedChars);

        using var gameTokenUnderExtinctName = await SendWithCookieAsync(client, "/extinct/",
            "animaldatabase.extinct-access", gameCookie);
        using var extinctTokenUnderGameName = await SendWithCookieAsync(client, "/game/",
            "animaldatabase.game-access", extinctCookie);
        using var expiredResponse = await SendWithCookieAsync(client, "/game/",
            "animaldatabase.game-access", expired);
        using var tamperedResponse = await SendWithCookieAsync(client, "/game/",
            "animaldatabase.game-access", tampered);

        Assert.Equal(HttpStatusCode.Unauthorized, gameTokenUnderExtinctName.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, extinctTokenUnderGameName.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, tamperedResponse.StatusCode);
    }

    [Fact]
    public async Task Changing_the_admin_key_invalidates_an_existing_section_cookie()
    {
        using var originalFactory = CreateFactory();
        using var originalClient = CreateClient(originalFactory);
        var gameCookie = await CreateCookieAsync(originalClient, "/api/game-access", "animaldatabase.game-access");
        using var rotatedFactory = CreateFactory(new() { [AdminKey.ConfigurationKey] = "rotated-test-admin-key" });
        using var rotatedClient = CreateClient(rotatedFactory);
        using var response = await SendWithCookieAsync(rotatedClient, "/game/", "animaldatabase.game-access",
            gameCookie);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Missing_admin_key_keeps_cookies_invalid_and_denies_the_section()
    {
        using var factory = CreateFactory(new() { [AdminKey.ConfigurationKey] = "" });
        using var client = CreateClient(factory);
        using var post = await SendWithKeyAsync(client, "/api/game-access", ApiFactory.TestKey, HttpMethod.Post);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/game/");
        request.Headers.Add("Cookie", "animaldatabase.game-access=not-a-token");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, post.StatusCode);
        Assert.Equal("no-store", post.Headers.CacheControl?.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/game-access", "animaldatabase.game-access", "/game")]
    [InlineData("/api/extinct-access", "animaldatabase.extinct-access", "/extinct")]
    public async Task Post_access_sets_a_signed_scoped_cookie_for_thirty_days(string path, string cookieName,
        string cookiePath)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);
        using var response = await SendWithKeyAsync(client, path, ApiFactory.TestKey, HttpMethod.Post);
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Contains(cookieName + "=", setCookie);
        Assert.Contains("path=" + cookiePath, setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("max-age=2592000", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ApiFactory.TestKey, setCookie);
    }

    [Theory]
    [InlineData("/api/game-access")]
    [InlineData("/api/extinct-access")]
    public async Task Post_access_rejects_missing_wrong_tester_and_unconfigured_admin_keys(string path)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);
        using var anonymous = await client.PostAsync(path, null);
        using var wrong = await SendWithKeyAsync(client, path, "wrong-test-key", HttpMethod.Post);
        using var tester = await SendWithKeyAsync(client, path, ApiFactory.TesterKey, HttpMethod.Post);
        using var noAdminFactory = CreateFactory(new() { [AdminKey.ConfigurationKey] = "" });
        using var noAdminClient = CreateClient(noAdminFactory);
        using var noAdmin = await noAdminClient.PostAsync(path, null);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, tester.StatusCode);
        Assert.Equal("Admin access is required.", await tester.Content.ReadAsStringAsync());
        Assert.False(tester.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, noAdmin.StatusCode);
        Assert.All(new[] { anonymous, wrong, tester, noAdmin }, response =>
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString()));
    }

    [Theory]
    [InlineData("/api/game-access", "animaldatabase.game-access", "/game")]
    [InlineData("/api/extinct-access", "animaldatabase.extinct-access", "/extinct")]
    public async Task Delete_access_clears_only_its_cookie(string path, string cookieName, string cookiePath)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);
        using var response = await client.DeleteAsync(path);
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Contains(cookieName + "=", setCookie);
        Assert.Contains("path=" + cookiePath, setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/api/game-access", "animaldatabase.game-access")]
    [InlineData("/api/extinct-access", "animaldatabase.extinct-access")]
    public async Task Access_status_uses_only_the_admin_header_and_ignores_cookies(string path, string cookieName)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);
        var cookie = await CreateCookieAsync(client, path, cookieName);
        using var cookieRequest = new HttpRequestMessage(HttpMethod.Get, path);
        cookieRequest.Headers.Add("Cookie", cookieName + "=" + cookie);
        using var anonymous = await client.SendAsync(cookieRequest);
        using var tester = await SendWithKeyAsync(client, path, ApiFactory.TesterKey);
        using var admin = await SendWithKeyAsync(client, path, ApiFactory.TestKey);

        foreach (var response in new[] { anonymous, tester, admin })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        }

        using var anonymousDocument = JsonDocument.Parse(await anonymous.Content.ReadAsStringAsync());
        using var testerDocument = JsonDocument.Parse(await tester.Content.ReadAsStringAsync());
        using var adminDocument = JsonDocument.Parse(await admin.Content.ReadAsStringAsync());
        Assert.True(anonymousDocument.RootElement.GetProperty("adminOnly").GetBoolean());
        Assert.False(anonymousDocument.RootElement.GetProperty("allowed").GetBoolean());
        Assert.False(testerDocument.RootElement.GetProperty("allowed").GetBoolean());
        Assert.True(adminDocument.RootElement.GetProperty("allowed").GetBoolean());
    }

    [Theory]
    [InlineData("/api/game-access", "Game:AdminOnly")]
    [InlineData("/api/extinct-access", "Extinct:AdminOnly")]
    public async Task Access_status_reports_lock_off_as_allowed_even_without_a_key(string path, string setting)
    {
        using var factory = CreateFactory(new() { [setting] = "false" });
        using var client = CreateClient(factory);
        using var anonymous = await client.GetAsync(path);
        using var tester = await SendWithKeyAsync(client, path, ApiFactory.TesterKey);
        using var admin = await SendWithKeyAsync(client, path, ApiFactory.TestKey);

        foreach (var response in new[] { anonymous, tester, admin })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.False(document.RootElement.GetProperty("adminOnly").GetBoolean());
            Assert.True(document.RootElement.GetProperty("allowed").GetBoolean());
        }
    }

    [Fact]
    public async Task Missing_lock_settings_default_to_locked_for_files_and_status_endpoints()
    {
        using var factory = CreateFactory(new()
        {
            ["Game:AdminOnly"] = null,
            ["Extinct:AdminOnly"] = null
        });
        using var client = CreateClient(factory);
        using var gameFiles = await client.GetAsync("/game/");
        using var extinctFiles = await client.GetAsync("/extinct/");
        using var gameStatus = await client.GetAsync("/api/game-access");
        using var extinctStatus = await client.GetAsync("/api/extinct-access");
        using var gameDocument = JsonDocument.Parse(await gameStatus.Content.ReadAsStringAsync());
        using var extinctDocument = JsonDocument.Parse(await extinctStatus.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, gameFiles.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, extinctFiles.StatusCode);
        Assert.True(gameDocument.RootElement.GetProperty("adminOnly").GetBoolean());
        Assert.False(gameDocument.RootElement.GetProperty("allowed").GetBoolean());
        Assert.True(extinctDocument.RootElement.GetProperty("adminOnly").GetBoolean());
        Assert.False(extinctDocument.RootElement.GetProperty("allowed").GetBoolean());
    }

    [Fact]
    public async Task Locks_default_to_on_and_can_be_disabled_independently()
    {
        using var defaultFactory = CreateFactory();
        using var defaultClient = CreateClient(defaultFactory);
        using var defaultGame = await defaultClient.GetAsync("/game/");
        using var defaultExtinct = await defaultClient.GetAsync("/extinct/");

        Assert.Equal(HttpStatusCode.Unauthorized, defaultGame.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, defaultExtinct.StatusCode);

        using var gameOpenFactory = CreateFactory(new() { ["Game:AdminOnly"] = "false" });
        using var gameOpenClient = CreateClient(gameOpenFactory);
        using var openGame = await gameOpenClient.GetAsync("/game/");
        using var stillLockedExtinct = await gameOpenClient.GetAsync("/extinct/");
        Assert.Equal(HttpStatusCode.OK, openGame.StatusCode);
        Assert.Equal("no-cache", openGame.Headers.CacheControl?.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, stillLockedExtinct.StatusCode);

        using var extinctOpenFactory = CreateFactory(new() { ["Extinct:AdminOnly"] = "false" });
        using var extinctOpenClient = CreateClient(extinctOpenFactory);
        using var stillLockedGame = await extinctOpenClient.GetAsync("/game/");
        using var openExtinct = await extinctOpenClient.GetAsync("/extinct/");
        Assert.Equal(HttpStatusCode.Unauthorized, stillLockedGame.StatusCode);
        Assert.Equal(HttpStatusCode.OK, openExtinct.StatusCode);
        Assert.Equal("no-cache", openExtinct.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Game_fallback_uses_its_index_and_missing_assets_never_fall_back_to_another_site()
    {
        using var factory = CreateFactory(new() { ["Game:AdminOnly"] = "false" });
        using var client = CreateClient(factory);
        using var route = await client.GetAsync("/game/research/expedition");
        using var missingAsset = await client.GetAsync("/game/main-MISSING123.js");
        using var mainSite = await client.GetAsync("/animals/12");

        Assert.Equal(HttpStatusCode.OK, route.StatusCode);
        Assert.Contains(GameMarker, await route.Content.ReadAsStringAsync());
        Assert.DoesNotContain(MainMarker, await route.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, missingAsset.StatusCode);
        Assert.DoesNotContain(GameMarker, await missingAsset.Content.ReadAsStringAsync());
        Assert.DoesNotContain(MainMarker, await missingAsset.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, mainSite.StatusCode);
        Assert.Contains(MainMarker, await mainSite.Content.ReadAsStringAsync());
    }

    private ApiFactory CreateFactory(Dictionary<string, string?>? overrides = null)
    {
        var settings = new Dictionary<string, string?> { ["Spa:RootPath"] = _root };
        foreach (var (key, value) in overrides ?? [])
        {
            settings[key] = value;
        }

        return new ApiFactory(settings: settings);
    }

    private static HttpClient CreateClient(ApiFactory factory) => factory.CreateClient(
        new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private static async Task<string> CreateCookieAsync(HttpClient client, string path, string cookieName)
    {
        using var response = await SendWithKeyAsync(client, path, ApiFactory.TestKey, HttpMethod.Post);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var setCookie = response.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith(cookieName + "=", StringComparison.Ordinal));
        return setCookie.Split(';', 2)[0].Split('=', 2)[1];
    }

    private static Task<HttpResponseMessage> SendWithCookieAsync(HttpClient client, string path, string cookieName,
        string value)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", cookieName + "=" + value);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> SendWithKeyAsync(HttpClient client, string path, string key,
        HttpMethod? method = null)
    {
        var request = new HttpRequestMessage(method ?? HttpMethod.Get, path);
        request.Headers.Add(AdminKey.HeaderName, key);
        return client.SendAsync(request);
    }

    private static void AssertPrivateNoStore(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }
}