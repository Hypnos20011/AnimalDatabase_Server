using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace AnimalDatabase.Api.Tests;

public class CommonsPhotoCandidatesTests
{
    private const string ScientificName = "Okapia johnstoni";
    private const string CommonsCategory = "Okapia johnstoni";

    [Fact]
    public async Task Filters_nonphotos_and_unsupported_licences_and_refreshes_usage_after_page_cache()
    {
        using var harness = new Harness();
        harness.Handler.WikidataResponse = WikidataBindings(
            Binding("Q1", "Q7432", CommonsCategory));
        harness.Handler.CategoryPages["Category:" + CommonsCategory] = CategoryInfo(CommonsCategory, 3, 73);
        harness.Handler.MemberPages[string.Empty] = MemberPage(
            Photo("Okapi.jpg", "image/jpeg", "CC BY-SA 4.0", thumbnailQuery: "?utm_source=commons&width=320"),
            Photo("Okapi_range_map.jpg", "image/jpeg", "CC0", objectName: "Okapi range map"),
            Photo("Okapi.svg", "image/svg+xml", "CC0"),
            Photo("Okapi-ND.jpg", "image/jpeg", "CC BY-ND 4.0"));

        var first = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);

        Assert.True(first.CategoryFound);
        Assert.Equal(CommonsCategory, first.Category);
        Assert.Equal("wikidata", first.CategorySource);
        Assert.Equal(3, first.SubcategoryCount);
        Assert.Equal(73, first.TotalFiles);
        var candidate = Assert.Single(first.Candidates);
        Assert.Equal("Okapi.jpg", candidate.FileName);
        Assert.Equal(1600, candidate.Width);
        Assert.Equal(1200, candidate.Height);
        Assert.Equal("https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg", candidate.Url);
        Assert.Equal("https://upload.wikimedia.org/wikipedia/commons/thumb/1/12/Okapi.jpg/320px-Okapi.jpg?width=320",
            candidate.ThumbnailUrl);
        Assert.Equal("CC BY-SA 4.0", candidate.LicenseName);
        Assert.Equal("Photographer", candidate.Attribution);
        Assert.Null(candidate.UsedOnAnimal);
        Assert.Equal(new CommonsCandidatesHidden(1, 2), first.Hidden);
        Assert.Equal(3, harness.Handler.RequestedUris.Count);
        Assert.All(harness.Handler.UserAgents, value => Assert.Contains("AnimalDatabase/1.0", value));

        var imageLookup = new ImageCreditLookup(new HttpClient(new CommonsLicenseHandler()),
            new MediaSettings { AllowedHosts = ["upload.wikimedia.org"] });
        var prepared = Assert.Single(await imageLookup.PrepareForSaveAsync(
        [
            new CreateAnimalImageRequest
            {
                Kind = "unspecified",
                Url = candidate.Url,
                FocusX = 50,
                FocusY = 50
            }
        ]));
        Assert.Equal(candidate.LicenseName, prepared.LicenseName);
        Assert.Equal(candidate.LicenseUrl, prepared.LicenseUrl);
        var verifiedCredit = await imageLookup.LookupAsync(candidate.Url);
        Assert.Equal(candidate.LicenseId, verifiedCredit.LicenseId);

        var identityKey = Assert.Single(AnimalImageIdentity.Keys(candidate.Url));
        harness.Repository.Usage[identityKey] = new UsedOnAnimal(13, "Forest okapi");
        var second = await harness.Service.GetAsync(ScientificName, null, 27, Role.Tester);

        Assert.Equal(new UsedOnAnimal(13, "Forest okapi"), Assert.Single(second.Candidates).UsedOnAnimal);
        Assert.Equal(3, harness.Handler.RequestedUris.Count);
        Assert.Equal([null, 27], harness.Repository.ExcludedAnimalIds);
        Assert.Equal([Role.Tester, Role.Tester], harness.Repository.Viewers);
    }

    [Fact]
    public async Task Uses_signed_continuation_cursor_and_rejects_tampering_or_a_different_species()
    {
        using var harness = new Harness();
        harness.Handler.WikidataResponse = WikidataBindings(Binding("Q1", "Q7432", CommonsCategory));
        harness.Handler.CategoryPages["Category:" + CommonsCategory] = CategoryInfo(CommonsCategory, 0, 100);
        harness.Handler.MemberPages[string.Empty] = MemberPage([Photo("Okapi-1.jpg", "image/jpeg", "CC0")], "page-1");
        harness.Handler.MemberPages["page-1"] = MemberPage([Photo("Okapi-2.jpg", "image/jpeg", "CC0")], "page-2");
        harness.Handler.MemberPages["page-2"] = MemberPage([Photo("Okapi-3.jpg", "image/jpeg", "CC0")], "page-3");
        harness.Handler.MemberPages["page-3"] = MemberPage(Photo("Okapi-4.jpg", "image/jpeg", "CC0"));

        var first = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);

        Assert.Equal(3, first.Candidates.Count);
        Assert.NotNull(first.NextCursor);
        Assert.InRange(first.NextCursor!.Length, 1, 600);
        Assert.Matches("^[A-Za-z0-9._-]+$", first.NextCursor);
        var initialCallCount = harness.Handler.RequestedUris.Count;
        var signatureIndex = first.NextCursor.IndexOf('.') + 1;
        var alteredCursor = first.NextCursor[..signatureIndex] +
                            (first.NextCursor[signatureIndex] == 'a' ? "b" : "a") +
                            first.NextCursor[(signatureIndex + 1)..];
        var altered = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            harness.Service.GetAsync(ScientificName, alteredCursor, null, Role.Tester));
        var wrongSpecies = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            harness.Service.GetAsync("Panthera leo", first.NextCursor, null, Role.Tester));
        var injectedParameter = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            harness.Service.GetAsync(ScientificName, first.NextCursor + "&gcmcontinue=injected", null, Role.Tester));

        Assert.Equal(400, altered.StatusCode);
        Assert.Equal(CommonsPhotoCandidates.InvalidCursorMessage, altered.Message);
        Assert.Equal(400, wrongSpecies.StatusCode);
        Assert.Equal(400, injectedParameter.StatusCode);
        Assert.Equal(initialCallCount, harness.Handler.RequestedUris.Count);

        var next = await harness.Service.GetAsync(ScientificName, first.NextCursor, null, Role.Tester);

        Assert.Equal("Okapi-4.jpg", Assert.Single(next.Candidates).FileName);
        Assert.Null(next.NextCursor);
        Assert.Equal("page-3", HttpUtility.ParseQueryString(harness.Handler.RequestedUris.Last().Query)["gcmcontinue"]);
    }

    [Fact]
    public async Task Prefers_species_category_and_uses_the_canonical_redirect_title()
    {
        using var harness = new Harness();
        harness.Handler.WikidataResponse = WikidataBindings(
            Binding("Q90", "Q146", "Genus category"),
            Binding("Q20", "Q7432", "Redirected category"));
        harness.Handler.CategoryPages["Category:Redirected category"] = CategoryInfo("Canonical category", 2, 8);
        harness.Handler.MemberPages[string.Empty] = MemberPage();

        var result = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);

        Assert.Equal("Canonical category", result.Category);
        Assert.Equal("wikidata", result.CategorySource);
        Assert.Equal("https://commons.wikimedia.org/wiki/Category:Canonical_category", result.CategoryUrl);
        Assert.Equal(2, result.SubcategoryCount);
        Assert.Equal(8, result.TotalFiles);
        Assert.Contains(harness.Handler.RequestedUris, uri =>
            HttpUtility.ParseQueryString(uri.Query)["redirects"] == "1");
    }

    [Fact]
    public async Task Falls_back_to_exact_commons_search_and_returns_empty_when_no_category_exists()
    {
        using var harness = new Harness();
        harness.Handler.WikidataResponse = WikidataBindings();
        harness.Handler.CategoryPages["Category:" + ScientificName] = MissingCategory(ScientificName);
        harness.Handler.SearchResponse = SearchResults(
            "Category:Unrelated Okapia johnstoni collection", "Category:" + ScientificName);
        harness.Handler.CategoryPages["Category:" + ScientificName] = CategoryInfo(ScientificName, 1, 4);
        harness.Handler.MemberPages[string.Empty] = MemberPage();

        var found = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);

        Assert.True(found.CategoryFound);
        Assert.Equal("commons-title", found.CategorySource);
        Assert.Equal(0, harness.Handler.SearchRequests);

        using var missingHarness = new Harness();
        missingHarness.Handler.WikidataResponse = WikidataBindings();
        missingHarness.Handler.CategoryPages["Category:" + ScientificName] = MissingCategory(ScientificName);
        missingHarness.Handler.SearchResponse = SearchResults("Category:Unrelated Okapia johnstoni collection");

        var missing = await missingHarness.Service.GetAsync(ScientificName, null, null, Role.Tester);

        Assert.False(missing.CategoryFound);
        Assert.Null(missing.Category);
        Assert.Empty(missing.Candidates);
        Assert.Equal(0, missingHarness.Handler.MemberRequests);
        Assert.Equal(1, missingHarness.Handler.SearchRequests);
    }

    [Fact]
    public async Task Uses_commons_search_after_a_missing_exact_title_category()
    {
        using var harness = new Harness();
        harness.Handler.WikidataResponse = WikidataBindings();
        harness.Handler.AddCategoryResponses("Category:" + ScientificName,
            MissingCategory(ScientificName), CategoryInfo(ScientificName, 1, 4));
        harness.Handler.SearchResponse = SearchResults(
            "Category:Unrelated Okapia johnstoni collection", "Category:" + ScientificName);
        harness.Handler.MemberPages[string.Empty] = MemberPage();

        var result = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);

        Assert.True(result.CategoryFound);
        Assert.Equal("commons-search", result.CategorySource);
        Assert.Equal(1, harness.Handler.SearchRequests);
        Assert.Equal(1, harness.Handler.MemberRequests);
    }

    [Fact]
    public async Task Offers_the_pickable_licence_matrix_and_counts_all_requested_filter_reasons()
    {
        using var harness = new Harness();
        harness.Handler.WikidataResponse = WikidataBindings(Binding("Q1", "Q7432", CommonsCategory));
        harness.Handler.CategoryPages["Category:" + CommonsCategory] = CategoryInfo(CommonsCategory, 0, 20);
        var allowedLicences = new[]
        {
            "CC0", "Public domain", "CC BY 2.0", "CC BY 2.5", "CC BY 3.0", "CC BY 4.0",
            "CC BY-SA 2.0", "CC BY-SA 2.5", "CC BY-SA 3.0", "CC BY-SA 4.0", "CC BY-SA 3.0 de",
            "CC BY-NC 4.0", "CC BY-NC-SA 4.0"
        };
        var members = allowedLicences.Select((license, index) => Photo($"Okapi_{index}.jpg",
                index == 0 ? "image/png" : index == 1 ? "image/webp" : "image/jpeg", license))
            .Concat(
            [
                Photo("Okapi.gif", "image/gif", "CC0"),
                Photo("Okapi.svg", "image/svg+xml", "CC0"),
                Photo("Distribution_map.png", "image/png", "CC0"),
                Photo("Okapi_drawing.jpg", "image/jpeg", "CC0", "Drawing of an okapi"),
                Photo("Okapi_range_map.jpg", "image/jpeg", "CC0"),
                Photo("Extinct_animals_(Page_163)_BHL20384746.jpg", "image/jpeg", "Public domain"),
                Photo("Okapi-nd.jpg", "image/jpeg", "CC BY-ND 4.0"),
                Photo("Okapi-gfdl.jpg", "image/jpeg", "GNU Free Documentation License"),
                Photo("Okapi-attribution.jpg", "image/jpeg", "Attribution"),
                Photo("Okapi-fair-use.jpg", "image/jpeg", "Fair use")
            ]).ToArray();
        harness.Handler.MemberPages[string.Empty] = MemberPage(members);

        var result = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);

        Assert.Equal(13, result.Candidates.Count);
        Assert.Equal(4, result.Hidden.Licence);
        Assert.Equal(6, result.Hidden.NotPhoto);
        Assert.Contains(result.Candidates, candidate => candidate.LicenseId is null
                                                         && candidate.LicenseName == "CC BY-SA 3.0 de");
        Assert.Contains(result.Candidates, candidate => candidate.LicenseName == "Public domain"
                                                         && candidate.LicenseId == "public-domain");
        Assert.Contains(result.Candidates, candidate => candidate.FileName == "Okapi 0.jpg"
                                                         && candidate.LicenseId == "cc0");
        Assert.Contains(result.Candidates, candidate => candidate.FileName == "Okapi 1.jpg"
                                                         && candidate.LicenseName == "Public domain");
        Assert.Contains(result.Candidates, candidate => candidate.LicenseName == "CC BY-NC 4.0"
                                                         && candidate.LicenseId == "cc-by-nc-4.0");
        Assert.Contains(result.Candidates, candidate => candidate.LicenseName == "CC BY-NC-SA 4.0"
                                                         && candidate.LicenseId == "cc-by-nc-sa-4.0");
    }

    [Fact]
    public async Task Returns_original_width_and_height_for_small_images()
    {
        using var harness = new Harness();
        harness.Handler.WikidataResponse = WikidataBindings(Binding("Q1", "Q7432", CommonsCategory));
        harness.Handler.CategoryPages["Category:" + CommonsCategory] = CategoryInfo(CommonsCategory, 0, 1);
        harness.Handler.MemberPages[string.Empty] = MemberPage(
            Photo("Penguinu.jpg", "image/jpeg", "CC0", width: 414, height: 295));

        var result = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);

        var candidate = Assert.Single(result.Candidates);
        Assert.Equal(414, candidate.Width);
        Assert.Equal(295, candidate.Height);
    }

    [Fact]
    public async Task Stops_after_the_12_candidate_target_without_dropping_the_fetched_page()
    {
        using var harness = new Harness();
        harness.Handler.WikidataResponse = WikidataBindings(Binding("Q1", "Q7432", CommonsCategory));
        harness.Handler.CategoryPages["Category:" + CommonsCategory] = CategoryInfo(CommonsCategory, 0, 100);
        harness.Handler.MemberPages[string.Empty] = MemberPage(
            Enumerable.Range(1, 13).Select(index => Photo($"Okapi_{index}.jpg", "image/jpeg", "CC0")).ToArray(),
            "later-page");
        harness.Handler.MemberPages["later-page"] = MemberPage(Photo("Okapi-later.jpg", "image/jpeg", "CC0"));

        var result = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);

        Assert.Equal(13, result.Candidates.Count);
        Assert.NotNull(result.NextCursor);
        Assert.Equal(1, harness.Handler.MemberRequests);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("Okapia johnstoni/invalid")]
    [InlineData("Panthera leo?query")]
    public async Task Rejects_invalid_scientific_names_without_upstream_requests(string scientificName)
    {
        using var harness = new Harness();

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            harness.Service.GetAsync(scientificName, null, null, Role.Tester));

        Assert.Equal(400, error.StatusCode);
        Assert.Equal("Enter a scientific name first.", error.Message);
        Assert.Empty(harness.Handler.RequestedUris);
    }

    [Fact]
    public async Task Maps_upstream_rate_limit_to_friendly_bad_gateway_without_retrying()
    {
        using var harness = new Harness();
        harness.Handler.WikidataStatus = HttpStatusCode.TooManyRequests;

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            harness.Service.GetAsync(ScientificName, null, null, Role.Tester));

        Assert.Equal(502, error.StatusCode);
        Assert.Equal(CommonsPhotoCandidates.UpstreamUnavailableMessage, error.Message);
        Assert.Single(harness.Handler.RequestedUris);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Maps_commons_failures_to_bad_gateway_and_does_not_cache_them(HttpStatusCode status)
    {
        using var harness = new Harness();
        harness.Handler.WikidataResponse = WikidataBindings(Binding("Q1", "Q7432", CommonsCategory));
        harness.Handler.CommonsStatus = status;

        var firstError = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            harness.Service.GetAsync(ScientificName, null, null, Role.Tester));

        Assert.Equal(502, firstError.StatusCode);
        Assert.Equal(CommonsPhotoCandidates.UpstreamUnavailableMessage, firstError.Message);
        Assert.Equal(2, harness.Handler.RequestedUris.Count);
        harness.Handler.CommonsStatus = null;
        harness.Handler.CategoryPages["Category:" + CommonsCategory] = CategoryInfo(CommonsCategory, 0, 0);
        harness.Handler.MemberPages[string.Empty] = MemberPage();

        var second = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);

        Assert.True(second.CategoryFound);
        Assert.Equal(5, harness.Handler.RequestedUris.Count);
    }

    [Theory]
    [InlineData("{\"error\":{\"code\":\"maxlag\"}}")]
    [InlineData("not json")]
    public async Task Maps_wikidata_maxlag_and_invalid_json_to_bad_gateway(string response)
    {
        using var harness = new Harness();
        harness.Handler.WikidataResponse = response;

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            harness.Service.GetAsync(ScientificName, null, null, Role.Tester));

        Assert.Equal(502, error.StatusCode);
        Assert.Equal(CommonsPhotoCandidates.UpstreamUnavailableMessage, error.Message);
        Assert.Single(harness.Handler.RequestedUris);
    }

    [Theory]
    [InlineData("{\"error\":{\"code\":\"maxlag\"}}")]
    [InlineData("not json")]
    public async Task Maps_commons_maxlag_and_invalid_json_to_bad_gateway(string response)
    {
        using var harness = new Harness();
        harness.Handler.WikidataResponse = WikidataBindings(Binding("Q1", "Q7432", CommonsCategory));
        harness.Handler.CommonsResponse = response;

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            harness.Service.GetAsync(ScientificName, null, null, Role.Tester));

        Assert.Equal(502, error.StatusCode);
        Assert.Equal(CommonsPhotoCandidates.UpstreamUnavailableMessage, error.Message);
        Assert.Equal(2, harness.Handler.RequestedUris.Count);
    }

    [Fact]
    public async Task Maps_an_upstream_timeout_to_bad_gateway()
    {
        using var harness = new Harness();
        harness.Handler.TimeoutWikidata = true;

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            harness.Service.GetAsync(ScientificName, null, null, Role.Tester));

        Assert.Equal(502, error.StatusCode);
        Assert.Equal(CommonsPhotoCandidates.UpstreamUnavailableMessage, error.Message);
        Assert.Single(harness.Handler.RequestedUris);
    }

    [Fact]
    public async Task Does_not_cache_a_not_found_category_for_longer_than_one_hour()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        using var harness = new Harness(clock);
        harness.Handler.WikidataResponse = WikidataBindings();
        harness.Handler.CategoryPages["Category:" + ScientificName] = MissingCategory(ScientificName);
        harness.Handler.SearchResponse = SearchResults();

        var first = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);
        var cached = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);
        Assert.False(first.CategoryFound);
        Assert.False(cached.CategoryFound);
        Assert.Equal(3, harness.Handler.RequestedUris.Count);

        clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        var afterExpiry = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);

        Assert.False(afterExpiry.CategoryFound);
        Assert.Equal(6, harness.Handler.RequestedUris.Count);
    }

    [Fact]
    public async Task Keeps_found_categories_for_24_hours_and_candidate_pages_for_10_minutes()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        using var harness = new Harness(clock);
        harness.Handler.WikidataResponse = WikidataBindings(Binding("Q1", "Q7432", CommonsCategory));
        harness.Handler.CategoryPages["Category:" + CommonsCategory] = CategoryInfo(CommonsCategory, 0, 0);
        harness.Handler.MemberPages[string.Empty] = MemberPage();

        _ = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);
        _ = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);
        Assert.Equal(3, harness.Handler.RequestedUris.Count);

        clock.Advance(TimeSpan.FromHours(23));
        _ = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);
        Assert.Equal(4, harness.Handler.RequestedUris.Count);

        clock.Advance(TimeSpan.FromHours(2));
        _ = await harness.Service.GetAsync(ScientificName, null, null, Role.Tester);
        Assert.Equal(7, harness.Handler.RequestedUris.Count);
    }

    [Fact]
    public async Task Image_lookup_returns_a_fresh_usage_hint_and_excludes_the_current_animal()
    {
        const string url = "https://legacy.example/photo.jpg";
        var repository = new UsageRepository();
        var key = Assert.Single(AnimalImageIdentity.Keys(url));
        repository.Usage[key] = new UsedOnAnimal(13, "Existing animal");
        using var factory = new ApiFactory(animalRepository: repository);
        var client = factory.CreateClient();

        using var firstRequest = ImageLookupRequest(url, 27);
        using var firstResponse = await client.SendAsync(firstRequest);
        using var firstDocument = JsonDocument.Parse(await firstResponse.Content.ReadAsStringAsync());
        using var secondRequest = ImageLookupRequest(url, 13);
        using var secondResponse = await client.SendAsync(secondRequest);
        using var secondDocument = JsonDocument.Parse(await secondResponse.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(13, firstDocument.RootElement.GetProperty("usedOnAnimal").GetProperty("id").GetInt32());
        Assert.Equal("Existing animal",
            firstDocument.RootElement.GetProperty("usedOnAnimal").GetProperty("commonName").GetString());
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        Assert.Equal(JsonValueKind.Null, secondDocument.RootElement.GetProperty("usedOnAnimal").ValueKind);
        Assert.Equal([27, 13], repository.ExcludedAnimalIds);
        Assert.Equal([Role.Tester, Role.Tester], repository.Viewers);
    }

    [Fact]
    public async Task Usage_hints_obey_pending_and_rejected_animal_visibility()
    {
        const string url = "https://legacy.example/photo.jpg";
        var repository = new UsageRepository();
        var key = Assert.Single(AnimalImageIdentity.Keys(url));
        repository.Usage[key] = new UsedOnAnimal(13, "Hidden animal");
        repository.Statuses[13] = AnimalStatus.Pending;
        using var factory = new ApiFactory(animalRepository: repository);
        var client = factory.CreateClient();

        using var pendingRequest = ImageLookupRequest(url, 27);
        using var pendingResponse = await client.SendAsync(pendingRequest);
        using var pendingDocument = JsonDocument.Parse(await pendingResponse.Content.ReadAsStringAsync());
        repository.Statuses[13] = AnimalStatus.Rejected;
        using var testerRejectedRequest = ImageLookupRequest(url, 27);
        using var testerRejectedResponse = await client.SendAsync(testerRejectedRequest);
        using var testerRejectedDocument = JsonDocument.Parse(await testerRejectedResponse.Content.ReadAsStringAsync());
        using var adminRequest = ImageLookupRequest(url, 27, ApiFactory.TestKey);
        using var adminResponse = await client.SendAsync(adminRequest);
        using var adminDocument = JsonDocument.Parse(await adminResponse.Content.ReadAsStringAsync());
        using var anonymousResponse = await client.GetAsync("/api/images/lookup?url=" + Uri.EscapeDataString(url));

        Assert.Equal(HttpStatusCode.OK, pendingResponse.StatusCode);
        Assert.Equal(13, pendingDocument.RootElement.GetProperty("usedOnAnimal").GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.OK, testerRejectedResponse.StatusCode);
        Assert.Equal(JsonValueKind.Null, testerRejectedDocument.RootElement.GetProperty("usedOnAnimal").ValueKind);
        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);
        Assert.Equal(13, adminDocument.RootElement.GetProperty("usedOnAnimal").GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);
    }

    [Fact]
    public void Commons_original_thumb_and_openverse_references_have_stable_identity_keys()
    {
        const string original = "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg";
        const string thumb = "https://upload.wikimedia.org/wikipedia/commons/thumb/1/12/Okapi.jpg/320px-Okapi.jpg?utm_source=one";
        const string openverseId = "550e8400-e29b-41d4-a716-446655440000";

        Assert.Equal(AnimalImageIdentity.Keys(original), AnimalImageIdentity.Keys(thumb));
        Assert.Equal("commons:Okapi.jpg", Assert.Single(AnimalImageIdentity.Keys(original)));
        Assert.Equal("wikipedia-fr:Okapi.jpg", Assert.Single(AnimalImageIdentity.Keys(
            "https://upload.wikimedia.org/wikipedia/fr/1/12/Okapi.jpg")));
        Assert.Equal(AnimalImageIdentity.Keys("https://upload.wikimedia.org/wikipedia/commons/1/12/An%20Okapi_File.jpg"),
            AnimalImageIdentity.Keys("https://thumb.wikimedia.org/wikipedia/commons/thumb/1/12/An_Okapi%20File.jpg/320px-An_Okapi_File.jpg"));
        Assert.Equal("openverse:" + openverseId, Assert.Single(AnimalImageIdentity.Keys(
            "https://openverse.org/image/" + openverseId)));
        Assert.True(AnimalImageIdentity.SamePhoto(original, null, thumb, null));
    }

    private static string WikidataBindings(params object[] bindings) => JsonSerializer.Serialize(new
    {
        results = new { bindings }
    });

    private static object Binding(string qid, string rank, string category) => new
    {
        item = new { value = "http://www.wikidata.org/entity/" + qid },
        rank = new { value = "http://www.wikidata.org/entity/" + rank },
        category = new { value = category }
    };

    private static string CategoryInfo(string title, int subcategories, int files) => JsonSerializer.Serialize(new
    {
        query = new
        {
            pages = new[]
            {
                new
                {
                    title = "Category:" + title,
                    categoryinfo = new { subcats = subcategories, files }
                }
            }
        }
    });

    private static string MissingCategory(string title) => JsonSerializer.Serialize(new
    {
        query = new { pages = new[] { new { title = "Category:" + title, missing = true } } }
    });

    private static string SearchResults(params string[] titles) => JsonSerializer.Serialize(new
    {
        query = new { search = titles.Select(title => new { title }).ToArray() }
    });

    private static string MemberPage(params object[] members) => MemberPage(members, null);

    private static string MemberPage(object[] members, string? nextPage)
    {
        var result = new Dictionary<string, object> { ["query"] = new { pages = members } };
        if (nextPage is not null)
        {
            result["continue"] = new { @continue = "-||", gcmcontinue = nextPage };
        }

        return JsonSerializer.Serialize(result);
    }

    private static HttpRequestMessage ImageLookupRequest(string url, int animalId,
        string? apiKey = ApiFactory.TesterKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Get,
            "/api/images/lookup?url=" + Uri.EscapeDataString(url) + "&animalId=" + animalId);
        if (apiKey is not null)
        {
            request.Headers.Add("X-Admin-Key", apiKey);
        }

        return request;
    }

    private static object Photo(string fileName, string mime, string licenseName,
        string objectName = "Okapi in forest", string thumbnailQuery = "", int width = 1600, int height = 1200)
    {
        var encodedFileName = Uri.EscapeDataString(fileName);
        return new
        {
            title = "File:" + fileName,
            imageinfo = new[]
            {
                new
                {
                    url = "https://upload.wikimedia.org/wikipedia/commons/1/12/" + encodedFileName + "?utm_source=commons",
                    thumburl = "https://upload.wikimedia.org/wikipedia/commons/thumb/1/12/" + encodedFileName
                               + "/320px-" + encodedFileName + thumbnailQuery,
                    descriptionurl = "https://commons.wikimedia.org/wiki/File:" + encodedFileName,
                    width,
                    height,
                    mime,
                    extmetadata = new
                    {
                        ObjectName = new { value = objectName },
                        ImageDescription = new { value = "A wild okapi photograph." },
                        Categories = new { value = "Okapi photographs" },
                        DateTimeOriginal = new { value = "2024-01-02" },
                        Artist = new { value = "Photographer / " + licenseName },
                        LicenseShortName = new { value = licenseName },
                        LicenseUrl = new
                        {
                            value = LicenseUrl(licenseName)
                        }
                    }
                }
            }
        };
    }

    private static string? LicenseUrl(string licenseName)
    {
        if (licenseName.Equals("CC0", StringComparison.OrdinalIgnoreCase))
        {
            return "https://creativecommons.org/publicdomain/zero/1.0/";
        }

        if (licenseName.Equals("Public domain", StringComparison.OrdinalIgnoreCase))
        {
            return "https://creativecommons.org/publicdomain/mark/1.0/";
        }

        var match = System.Text.RegularExpressions.Regex.Match(licenseName,
            @"^CC BY(?<family>-SA|-NC|-ND)? (?<version>\d+\.\d+)(?: (?<port>[a-z]{2}))?$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return licenseName.Contains("GFDL", StringComparison.OrdinalIgnoreCase)
                ? "https://www.gnu.org/licenses/fdl-1.3.html"
                : null;
        }

        var family = match.Groups["family"].Value.ToLowerInvariant() switch
        {
            "-sa" => "by-sa",
            "-nc" => "by-nc",
            "-nd" => "by-nd",
            _ => "by"
        };
        var port = match.Groups["port"].Success ? match.Groups["port"].Value.ToLowerInvariant() + "/" : string.Empty;
        return $"https://creativecommons.org/licenses/{family}/{match.Groups["version"].Value}/{port}";
    }

    private sealed class CommonsLicenseHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            const string response = """
                {"query":{"pages":[{"imageinfo":[{"descriptionurl":"https://commons.wikimedia.org/wiki/File:Okapi.jpg","width":1600,"height":1200,"extmetadata":{"Artist":{"value":"Photographer"},"LicenseShortName":{"value":"CC BY-SA 4.0"},"LicenseUrl":{"value":"https://creativecommons.org/licenses/by-sa/4.0/"}}}]}]}}
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class Harness : IDisposable
    {
        private readonly HttpClient _client;
        private readonly MemoryCache _cache = new(new MemoryCacheOptions());

        public Harness(TimeProvider? timeProvider = null)
        {
            Handler = new CandidateHandler();
            Repository = new UsageRepository();
            _client = new HttpClient(Handler);
            Service = new CommonsPhotoCandidates(_client, _cache, Repository,
                NullLogger<CommonsPhotoCandidates>.Instance, timeProvider);
        }

        public CandidateHandler Handler { get; }
        public UsageRepository Repository { get; }
        public CommonsPhotoCandidates Service { get; }

        public void Dispose()
        {
            _client.Dispose();
            _cache.Dispose();
        }
    }

    private sealed class CandidateHandler : HttpMessageHandler
    {
        public string WikidataResponse { get; set; } = WikidataBindings();
        public string SearchResponse { get; set; } = SearchResults();
        public HttpStatusCode? WikidataStatus { get; set; }
        public bool TimeoutWikidata { get; set; }
        public HttpStatusCode? CommonsStatus { get; set; }
        public string? CommonsResponse { get; set; }
        public Dictionary<string, string> CategoryPages { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, Queue<string>> CategoryPageSequences { get; } =
            new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> MemberPages { get; } = new(StringComparer.Ordinal);
        public List<Uri> RequestedUris { get; } = [];
        public List<string> UserAgents { get; } = [];
        public int SearchRequests { get; private set; }
        public int MemberRequests { get; private set; }

        public void AddCategoryResponses(string title, params string[] responses) =>
            CategoryPageSequences[title] = new Queue<string>(responses);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var query = HttpUtility.ParseQueryString(uri.Query);
            RequestedUris.Add(uri);
            UserAgents.Add(request.Headers.UserAgent.ToString());
            if (uri.Host == "query.wikidata.org")
            {
                if (TimeoutWikidata)
                {
                    return Task.FromException<HttpResponseMessage>(new TaskCanceledException());
                }

                return Task.FromResult(Response(WikidataStatus ?? HttpStatusCode.OK, WikidataResponse));
            }

            if (CommonsStatus is not null)
            {
                return Task.FromResult(Response(CommonsStatus.Value, CommonsResponse ?? "{}"));
            }

            if (CommonsResponse is not null)
            {
                return Task.FromResult(Response(HttpStatusCode.OK, CommonsResponse));
            }

            if (query["prop"] == "categoryinfo")
            {
                var title = query["titles"] ?? string.Empty;
                if (CategoryPageSequences.TryGetValue(title, out var sequence) && sequence.Count > 0)
                {
                    return Task.FromResult(Response(HttpStatusCode.OK, sequence.Dequeue()));
                }

                return Task.FromResult(CategoryPages.TryGetValue(title, out var category)
                    ? Response(HttpStatusCode.OK, category)
                    : Response(HttpStatusCode.OK, MissingCategory(title["Category:".Length..])));
            }

            if (query["list"] == "search")
            {
                SearchRequests++;
                return Task.FromResult(Response(HttpStatusCode.OK, SearchResponse));
            }

            if (query["generator"] == "categorymembers")
            {
                MemberRequests++;
                var continuation = query["gcmcontinue"] ?? string.Empty;
                return Task.FromResult(Response(HttpStatusCode.OK,
                    MemberPages.GetValueOrDefault(continuation) ?? MemberPage()));
            }

            return Task.FromResult(Response(HttpStatusCode.BadRequest, "{}"));
        }

        private static HttpResponseMessage Response(HttpStatusCode status, string content) => new(status)
        {
            Content = new StringContent(content, Encoding.UTF8, "application/json")
        };
    }

    private sealed class UsageRepository : IAnimalRepository
    {
        public Dictionary<string, UsedOnAnimal> Usage { get; } = new(StringComparer.Ordinal);
        public Dictionary<int, string> Statuses { get; } = new();
        public List<int?> ExcludedAnimalIds { get; } = [];
        public List<Role?> Viewers { get; } = [];

        public Task<IReadOnlyDictionary<string, UsedOnAnimal>> FindUsedImagesAsync(IReadOnlySet<string> identityKeys,
            Role? viewer, int? excludedAnimalId = null, CancellationToken cancellationToken = default)
        {
            ExcludedAnimalIds.Add(excludedAnimalId);
            Viewers.Add(viewer);
            var visibleStatuses = AnimalVisibility.StatusesFor(viewer);
            IReadOnlyDictionary<string, UsedOnAnimal> matches = Usage
                .Where(entry => identityKeys.Contains(entry.Key)
                                && entry.Value.Id != excludedAnimalId
                                && visibleStatuses.Contains(Statuses.GetValueOrDefault(entry.Value.Id,
                                    AnimalStatus.Approved)))
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
            return Task.FromResult(matches);
        }

        public Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<PagedResult<Animal>> GetPageAsync(Role? viewer, int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<Animal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<string>> GetEndemicPlacesAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AnimalCreateResult> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role submitter, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request,
            IReadOnlyList<AnimalImage> images, Role editor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<Animal>> GetPendingAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<PagedResult<Animal>> GetPendingPageAsync(int page, int pageSize,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalReviewResult> RejectAsync(int id, string? note,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan elapsed) => _now += elapsed;
    }
}