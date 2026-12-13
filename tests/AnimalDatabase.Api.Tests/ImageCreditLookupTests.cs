using System.Net;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Tests;

public class ImageCreditLookupTests
{
    private const string Id = "550e8400-e29b-41d4-a716-446655440000";
    private const string UnsupportedSourceMessage =
        "Only Wikimedia Commons, Wikipedia, Openverse or iNaturalist photo picker images can be added. For other sites, find the image on openverse.org and paste that link.";

    private static ImageCreditLookup CreateLookup(FixtureHttpHandler handler, params string[] allowedHosts)
    {
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.openverse.org/") };
        return new ImageCreditLookup(client, new MediaSettings { AllowedHosts = allowedHosts });
    }

    private static string OpenverseImage(string license = "by-sa", string url = "http://live.staticflickr.com/photo.jpg")
    {
        var licenseFamily = license.StartsWith("by-nc-sa", StringComparison.OrdinalIgnoreCase) ? "by-nc-sa"
            : license.StartsWith("by-nc", StringComparison.OrdinalIgnoreCase) ? "by-nc"
            : license.StartsWith("by-sa", StringComparison.OrdinalIgnoreCase) ? "by-sa"
            : license.StartsWith("by-nd", StringComparison.OrdinalIgnoreCase) ? "by-nd"
            : license.StartsWith("by", StringComparison.OrdinalIgnoreCase) ? "by"
            : license.Equals("cc0", StringComparison.OrdinalIgnoreCase) ? "publicdomain/zero"
            : string.Empty;
        var licenseUrl = licenseFamily.Length == 0 ? "" : $"http://creativecommons.org/licenses/{licenseFamily}/4.0/";
        return $$"""
        {
          "url": "{{url}}",
          "creator": "  Photographer   Name ",
          "attribution": "Long Openverse attribution with a licence sentence",
          "foreign_landing_url": "http://openverse.org/image/{{Id}}",
          "license": "{{license}}",
          "license_version": "4.0",
          "license_url": "{{licenseUrl}}"
        }
        """;
    }

    [Theory]
    [InlineData("550e8400-e29b-41d4-a716-446655440000")]
    [InlineData("https://openverse.org/image/550e8400-e29b-41d4-a716-446655440000")]
    [InlineData("https://www.openverse.org/en/image/550e8400-e29b-41d4-a716-446655440000/?q=bird")]
    public async Task Looks_up_openverse_uuid_and_page_urls(string input)
    {
        var handler = new FixtureHttpHandler();
        handler.Override($"openverse/{Id}", OpenverseImage());
        var lookup = CreateLookup(handler, "live.staticflickr.com");

        var credit = await lookup.LookupAsync(input);

        Assert.Equal("https://live.staticflickr.com/photo.jpg", credit.Url);
        Assert.Equal("Photographer Name", credit.Attribution);
        Assert.Equal($"https://openverse.org/image/{Id}", credit.SourcePageUrl);
        Assert.Equal("CC BY-SA 4.0", credit.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by-sa/4.0/", credit.LicenseUrl);
        Assert.Equal($"openverse/{Id}", Assert.Single(handler.RequestedKeys));
    }

    [Theory]
    [InlineData("by", "2.0", "CC BY 2.0")]
    [InlineData("by-sa", "4.0", "CC BY-SA 4.0")]
    [InlineData("by-nc", "2.0", "CC BY-NC 2.0")]
    [InlineData("by-nc-sa", "2.0", "CC BY-NC-SA 2.0")]
    [InlineData("by-nc-sa", "4.0", "CC BY-NC-SA 4.0")]
    [InlineData("cc0", "4.0", "CC0")]
    [InlineData("pdm", "1.0", "Public domain")]
    public void Maps_supported_openverse_license_slugs(string slug, string version, string expected)
    {
        Assert.Equal(expected, ImageCreditLookup.MapOpenverseLicense(slug, version));
    }

    [Theory]
    [InlineData("by-nd")]
    [InlineData("by-nc-nd")]
    public async Task Rejects_openverse_no_derivatives_licenses(string slug)
    {
        var handler = new FixtureHttpHandler();
        handler.Override($"openverse/{Id}", OpenverseImage(slug));
        var lookup = CreateLookup(handler, "live.staticflickr.com");

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() => lookup.LookupAsync(Id));

        Assert.Equal(400, error.StatusCode);
        Assert.Equal(ImageCreditLookup.NoDerivativesMessage, error.Message);
        Assert.Single(handler.RequestedKeys);
    }

    [Fact]
    public async Task Rejects_unknown_licenses_and_disallowed_hosts()
    {
        var unknownHandler = new FixtureHttpHandler();
        unknownHandler.Override($"openverse/{Id}", OpenverseImage("unknown"));
        var unknown = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(unknownHandler, "live.staticflickr.com").LookupAsync(Id));
        Assert.Equal(400, unknown.StatusCode);
        Assert.Equal(
            "This photo's licence (unknown) can't be used. Allowed are CC0, Public domain, CC BY, CC BY-SA, CC BY-NC or CC BY-NC-SA.",
            unknown.Message);

        var hostHandler = new FixtureHttpHandler();
        hostHandler.Override($"openverse/{Id}", OpenverseImage(url: "https://unapproved.example/image.jpg"));
        var host = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(hostHandler, "live.staticflickr.com").LookupAsync(Id));
        Assert.Equal(400, host.StatusCode);
        Assert.Equal(
            "The image host 'unapproved.example' is not allowed for self-hosting. It can be added to Media:AllowedHosts.",
            host.Message);
    }

    [Fact]
    public async Task Missing_openverse_image_is_not_found()
    {
        var handler = new FixtureHttpHandler();
        handler.FailNext($"openverse/{Id}", HttpStatusCode.NotFound);

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(handler, "live.staticflickr.com").LookupAsync(Id));

        Assert.Equal(404, error.StatusCode);
        Assert.Equal("Couldn't find that Openverse image.", error.Message);
    }

    [Fact]
    public async Task Missing_wikimedia_file_is_not_found()
    {
        var handler = new FixtureHttpHandler();
        handler.FailNext("commons/File_Okapi.jpg", HttpStatusCode.NotFound);

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(handler, "upload.wikimedia.org").LookupAsync(
                "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg"));

        Assert.Equal(404, error.StatusCode);
        Assert.Equal("Couldn't find licence information for that image.", error.Message);
    }

    [Fact]
    public async Task Lookup_supports_wikipedia_local_uploads_and_canonicalizes_the_license()
    {
        const string fileName = "Synodontis-nigriventris-Zebra-ZA-GLA31-133.jpg";
        var handler = new FixtureHttpHandler();
        handler.Override($"imageinfo/File_{fileName}", """
        {
          "query": {
            "pages": [{
              "imageinfo": [{
                "descriptionurl": "https://de.wikipedia.org/wiki/Datei:Synodontis-nigriventris-Zebra-ZA-GLA31-133.jpg",
                "extmetadata": {
                  "Artist": { "value": "<a href=\"https://de.wikipedia.org/wiki/Benutzer:Haps\">Benutzer:Haps</a>" },
                  "LicenseShortName": { "value": "CC-by-sa 3.0" },
                  "LicenseUrl": { "value": "https://creativecommons.org/licenses/by-sa/3.0/" }
                }
              }]
            }]
          }
        }
        """);
        var lookup = CreateLookup(handler, "upload.wikimedia.org");

        var credit = await lookup.LookupAsync(
            "https://upload.wikimedia.org/wikipedia/de/7/70/Synodontis-nigriventris-Zebra-ZA-GLA31-133.jpg");

        Assert.Equal("Benutzer:Haps", credit.Attribution);
        Assert.Equal("https://de.wikipedia.org/wiki/Datei:Synodontis-nigriventris-Zebra-ZA-GLA31-133.jpg",
            credit.SourcePageUrl);
        Assert.Equal("CC BY-SA 3.0", credit.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by-sa/3.0/", credit.LicenseUrl);
        Assert.Equal("de.wikipedia.org", Assert.Single(handler.RequestedUris).Host);
    }

    [Theory]
    [InlineData("https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg", null)]
    [InlineData("https://thumb.wikimedia.org/wikipedia/commons/thumb/1/12/Okapi.jpg/220px-Okapi.jpg", null)]
    [InlineData("https://upload.wikimedia.org/wikipedia/de/7/70/Okapi.jpg", "de")]
    [InlineData("https://upload.wikimedia.org/wikipedia/de/thumb/7/70/Okapi.jpg/220px-Okapi.jpg", "de")]
    [InlineData("https://upload.wikimedia.org/wikipedia/en/7/70/Okapi.jpg", "en")]
    public void Wikimedia_file_paths_identify_commons_or_a_valid_local_wikipedia(
        string url, string? language)
    {
        Assert.True(ImageCreditLookup.TryGetWikimediaFileSource(url, out var source));
        Assert.Equal(language, source.Language);
    }

    [Theory]
    [InlineData("https://upload.wikimedia.org/wikipedia/de.example/7/70/Okapi.jpg")]
    [InlineData("https://upload.wikimedia.org/wikipedia/de/extra/7/70/Okapi.jpg")]
    [InlineData("https://upload.wikimedia.org/wikipedia/De/7/70/Okapi.jpg")]
    [InlineData("https://upload.wikimedia.org/wikipedia/de1/7/70/Okapi.jpg")]
    [InlineData("https://upload.wikimedia.org/wikipedia/abcdefghi/7/70/Okapi.jpg")]
    [InlineData("https://upload.wikimedia.org/wikibooks/commons/1/12/Okapi.jpg")]
    [InlineData("https://images.example.com/wikipedia/commons/1/12/Okapi.jpg")]
    [InlineData("https://upload.wikimedia.org:8443/wikipedia/commons/1/12/Okapi.jpg")]
    public void Rejects_non_wikipedia_projects_and_malformed_file_paths(string url)
    {
        Assert.False(ImageCreditLookup.IsWikimediaFileUrl(url));
    }

    [Theory]
    [InlineData("by-nc", "CC BY-NC 4.0", "https://creativecommons.org/licenses/by-nc/4.0/")]
    [InlineData("by-nc-sa", "CC BY-NC-SA 4.0", "https://creativecommons.org/licenses/by-nc-sa/4.0/")]
    public async Task Lookup_accepts_noncommercial_openverse_licenses(string slug, string expectedName,
        string expectedUrl)
    {
        var handler = new FixtureHttpHandler();
        handler.Override($"openverse/{Id}", OpenverseImage(slug));

        var credit = await CreateLookup(handler, "live.staticflickr.com").LookupAsync(Id);

        Assert.Equal(expectedName, credit.LicenseName);
        Assert.Equal(expectedUrl, credit.LicenseUrl);
    }

    [Fact]
    public async Task Lookup_rejects_openverse_results_without_license_metadata()
    {
        var handler = new FixtureHttpHandler();
        handler.Override($"openverse/{Id}", $$"""
        {
          "url": "https://live.staticflickr.com/photo.jpg",
          "creator": "Photographer",
          "foreign_landing_url": "https://openverse.org/image/{{Id}}"
        }
        """);

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(handler, "live.staticflickr.com").LookupAsync(Id));

        Assert.Equal(400, error.StatusCode);
        Assert.Equal(
            "This photo's licence (unknown) can't be used. Allowed are CC0, Public domain, CC BY, CC BY-SA, CC BY-NC or CC BY-NC-SA.",
            error.Message);
    }

    [Fact]
    public async Task Lookup_rejects_commons_images_without_a_license()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Okapi.jpg", """
        {
          "query": {
            "pages": [{
              "imageinfo": [{
                "descriptionurl": "https://commons.wikimedia.org/wiki/File:Okapi.jpg",
                "extmetadata": { "Artist": { "value": "Photographer" } }
              }]
            }]
          }
        }
        """);

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(handler, "upload.wikimedia.org").LookupAsync(
                "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg"));

        Assert.Equal(400, error.StatusCode);
        Assert.Equal(
            "This photo's licence (unknown) can't be used. Allowed are CC0, Public domain, CC BY, CC BY-SA, CC BY-NC or CC BY-NC-SA.",
            error.Message);
    }

    [Fact]
    public async Task Lookup_decodes_percent_encoded_file_names_before_building_the_wikipedia_title()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Clynotis_severus,_AF_2.jpg", CommonsImage("Photographer", "CC BY-SA 3.0"));

        var credit = await CreateLookup(handler, "upload.wikimedia.org").LookupAsync(
            "https://upload.wikimedia.org/wikipedia/commons/7/76/Clynotis_severus%2C_AF_2.jpg");

        Assert.Equal("CC BY-SA 3.0", credit.LicenseName);
        Assert.Contains("titles=File%3AClynotis%20severus%2C%20AF%202.jpg",
            Assert.Single(handler.RequestedUris).Query);
    }

    [Theory]
    [InlineData("CC0", "CC0", "https://creativecommons.org/publicdomain/zero/1.0/", "cc0")]
    [InlineData("Public domain", "Public domain", null, "public-domain")]
    [InlineData("CC BY-SA 3.0 de", "CC BY-SA 3.0 de",
        "https://creativecommons.org/licenses/by-sa/3.0/de/", null)]
    public async Task Lookup_returns_canonical_allowed_licenses_and_only_pickable_ids(
        string sourceName, string expectedName, string? expectedUrl, string? expectedId)
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Okapi.jpg", CommonsImage("Photographer", sourceName));

        var credit = await CreateLookup(handler, "upload.wikimedia.org").LookupAsync(
            "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg");

        Assert.Equal(expectedName, credit.LicenseName);
        Assert.Equal(expectedUrl, credit.LicenseUrl);
        Assert.Equal(expectedId, credit.LicenseId);
    }

    [Fact]
    public async Task Prepare_for_save_rejects_bare_third_party_image_urls()
    {
        var image = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = "https://live.staticflickr.com/photo.jpg"
        };

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(new FixtureHttpHandler(), "live.staticflickr.com").PrepareForSaveAsync([image]));

        Assert.Equal(400, error.StatusCode);
        Assert.StartsWith("Photo 1 (photo.jpg): ", error.Message);
        Assert.EndsWith(UnsupportedSourceMessage, error.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Prepare_for_save_rejects_transient_wikimedia_lookup_failures(HttpStatusCode statusCode)
    {
        var handler = new FixtureHttpHandler();
        handler.FailNext("commons/File_Okapi.jpg", statusCode);
        var image = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg"
        };

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(handler, "upload.wikimedia.org").PrepareForSaveAsync([image]));

        Assert.Equal(502, error.StatusCode);
        Assert.StartsWith("Photo 1 (Okapi.jpg): ", error.Message);
        Assert.EndsWith("Couldn't check the photo licence right now. Try again in a minute.", error.Message);
    }

    [Fact]
    public async Task Lookup_maps_wikimedia_timeouts_and_invalid_json_to_bad_gateway()
    {
        var timeoutHandler = new FixtureHttpHandler();
        timeoutHandler.ThrowNext("commons/File_Okapi.jpg", new TaskCanceledException("timeout"));
        var timeout = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(timeoutHandler, "upload.wikimedia.org").LookupAsync(
                "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg"));
        Assert.Equal(502, timeout.StatusCode);
        Assert.Equal(ImageCreditLookup.LicenseCheckUnavailableMessage, timeout.Message);

        var invalidJsonHandler = new FixtureHttpHandler();
        invalidJsonHandler.Override("commons/File_Okapi.jpg", "not json");
        var invalidJson = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(invalidJsonHandler, "upload.wikimedia.org").LookupAsync(
                "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg"));
        Assert.Equal(502, invalidJson.StatusCode);
        Assert.Equal(ImageCreditLookup.LicenseCheckUnavailableMessage, invalidJson.Message);

        var invalidShapeHandler = new FixtureHttpHandler();
        invalidShapeHandler.Override("commons/File_Okapi.jpg", "{\"query\":[]}");
        var invalidShape = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(invalidShapeHandler, "upload.wikimedia.org").LookupAsync(
                "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg"));
        Assert.Equal(502, invalidShape.StatusCode);
        Assert.Equal(ImageCreditLookup.LicenseCheckUnavailableMessage, invalidShape.Message);
    }

    [Fact]
    public async Task Prepare_for_save_uses_client_attribution_only_when_lookup_has_none()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Okapi.jpg", """
        {
          "query": {
            "pages": [{
              "imageinfo": [{
                "extmetadata": {
                  "LicenseShortName": { "value": "CC BY 2.0" },
                  "LicenseUrl": { "value": "https://creativecommons.org/licenses/by/2.0/" }
                }
              }]
            }]
          }
        }
        """);
        var image = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg",
            Attribution = "Client photographer",
            SourcePageUrl = "http://example.org/source",
            LicenseName = "GFDL"
        };

        var prepared = Assert.Single(await CreateLookup(handler, "upload.wikimedia.org").PrepareForSaveAsync([image]));

        Assert.Equal("Client photographer", prepared.Attribution);
        Assert.Equal("https://example.org/source", prepared.SourcePageUrl);
        Assert.Equal("CC BY 2.0", prepared.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by/2.0/", prepared.LicenseUrl);
    }

    [Fact]
    public async Task Preparing_two_unchanged_photos_and_one_new_photo_makes_only_one_lookup()
    {
        var handler = new FixtureHttpHandler();
        handler.Override($"openverse/{Id}", OpenverseImage());
        var lookup = CreateLookup(handler, "live.staticflickr.com");
        var storedImages = new[]
        {
            new AnimalImage
            {
                Id = 41,
                Url = "https://legacy.example/one.jpg",
                LicenseName = "GFDL 1.2",
                LicenseUrl = "https://www.gnu.org/licenses/fdl-1.2.html"
            },
            new AnimalImage
            {
                Id = 42,
                Url = "https://legacy.example/two.jpg"
            }
        };
        var requests = new[]
        {
            new CreateAnimalImageRequest
            {
                Kind = "unspecified",
                Url = storedImages[0].Url,
                LicenseName = storedImages[0].LicenseName,
                FocusX = 25,
                FocusY = 75
            },
            new CreateAnimalImageRequest { Kind = "unspecified", Url = storedImages[1].Url },
            new CreateAnimalImageRequest { Kind = "unspecified", Url = Id }
        };

        var prepared = await lookup.PrepareForSaveAsync(requests, storedImages);

        Assert.Equal([41, 42, 0], prepared.Select(image => image.Id));
        Assert.Equal(25, prepared[0].FocusX);
        Assert.Equal(75, prepared[0].FocusY);
        Assert.Equal(Id, prepared[2].OpenverseId);
        Assert.Equal($"openverse/{Id}", Assert.Single(handler.RequestedKeys));
    }

    [Fact]
    public async Task Openverse_redirects_and_rate_limits_are_reported_as_bad_gateway()
    {
        var redirectHandler = new FixtureHttpHandler();
        redirectHandler.FailNext($"openverse/{Id}", HttpStatusCode.Redirect);
        var redirect = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(redirectHandler, "live.staticflickr.com").LookupAsync(Id));
        Assert.Equal(502, redirect.StatusCode);
        Assert.Equal(ImageCreditLookup.LicenseCheckUnavailableMessage, redirect.Message);

        var rateLimitHandler = new FixtureHttpHandler();
        rateLimitHandler.FailNext($"openverse/{Id}", HttpStatusCode.TooManyRequests);
        var rateLimit = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(rateLimitHandler, "live.staticflickr.com").LookupAsync(Id));
        Assert.Equal(502, rateLimit.StatusCode);
        Assert.Equal(ImageCreditLookup.LicenseCheckUnavailableMessage, rateLimit.Message);
    }

    [Fact]
    public async Task Commons_credit_normalizes_links_and_removes_a_repeated_license_suffix()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Okapi.jpg", CommonsImage(
            "Photographer / CC BY-SA 4.0", "CC BY-SA 4.0"));
        var lookup = CreateLookup(handler, "upload.wikimedia.org");

        var credit = await lookup.LookupAsync(
            "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg?utm_source=site");

        Assert.Equal("Photographer", credit.Attribution);
        Assert.Equal("CC BY-SA 4.0", credit.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by-sa/4.0/", credit.LicenseUrl);
        Assert.Equal("https://commons.wikimedia.org/wiki/File:Okapi.jpg", credit.SourcePageUrl);
        Assert.Equal("https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg", credit.Url);
        Assert.Equal("commons/File_Okapi.jpg", Assert.Single(handler.RequestedKeys));
    }

    [Fact]
    public async Task Commons_no_derivatives_license_is_rejected_for_manual_lookup()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Okapi.jpg", CommonsImage("Photographer", "CC BY-ND 4.0"));
        var lookup = CreateLookup(handler, "upload.wikimedia.org");

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            lookup.LookupAsync("https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg"));

        Assert.Equal(400, error.StatusCode);
        Assert.Equal(ImageCreditLookup.NoDerivativesMessage, error.Message);
    }

    [Fact]
    public async Task Wikimedia_no_derivatives_license_is_rejected_before_save()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Okapi.jpg", CommonsImage("Photographer", "Some licence ND warning"));
        var lookup = CreateLookup(handler, "upload.wikimedia.org");
        var image = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg"
        };

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() => lookup.PrepareForSaveAsync([image]));

        Assert.Equal(400, error.StatusCode);
        Assert.StartsWith("Photo 1 (Okapi.jpg): ", error.Message);
        Assert.EndsWith(ImageCreditLookup.NoDerivativesMessage, error.Message);
    }

    [Fact]
    public async Task Commons_public_domain_without_a_link_keeps_a_null_license_url()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Okapi.jpg", """
        {
          "query": {
            "pages": [{
              "imageinfo": [{
                "descriptionurl": "https://commons.wikimedia.org/wiki/File:Okapi.jpg",
                "extmetadata": {
                  "Artist": { "value": "<span>Photographer</span>" },
                  "LicenseShortName": { "value": "Public domain" }
                }
              }]
            }]
          }
        }
        """);
        var lookup = CreateLookup(handler, "upload.wikimedia.org");

        var credit = await lookup.LookupAsync(
            "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg");

        Assert.Equal("Photographer", credit.Attribution);
        Assert.Equal("Public domain", credit.LicenseName);
        Assert.Null(credit.LicenseUrl);
    }

    [Fact]
    public async Task Wikimedian_openverse_results_use_commons_license_and_strip_tracking_parameters()
    {
        var handler = new FixtureHttpHandler();
        handler.Override($"openverse/{Id}", OpenverseImage(url:
            "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg?utm_source=openverse"));
        handler.Override("commons/File_Okapi.jpg", CommonsImage("Commons photographer", "CC BY 2.0"));
        var lookup = CreateLookup(handler, "upload.wikimedia.org");

        var credit = await lookup.LookupAsync(Id);

        Assert.Equal("https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg", credit.Url);
        Assert.Equal("Commons photographer", credit.Attribution);
        Assert.Equal("CC BY 2.0", credit.LicenseName);
        Assert.Contains("commons/File_Okapi.jpg", handler.RequestedKeys);
    }

    [Theory]
    [InlineData("live.staticflickr.com")]
    [InlineData("inaturalist-open-data.s3.amazonaws.com")]
    [InlineData("upload.wikimedia.org")]
    public async Task Accepts_each_supported_openverse_file_host(string host)
    {
        var handler = new FixtureHttpHandler();
        var fileUrl = host == "upload.wikimedia.org"
            ? "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg"
            : $"https://{host}/photo.jpg";
        handler.Override($"openverse/{Id}", OpenverseImage(url: fileUrl));
        if (host == "upload.wikimedia.org")
        {
            handler.Override("commons/File_Okapi.jpg", CommonsImage("Commons photographer", "CC BY 2.0"));
        }

        var credit = await CreateLookup(handler, host).LookupAsync(Id);

        Assert.StartsWith($"https://{host}/", credit.Url);
    }

    [Fact]
    public async Task Wikimedia_lookup_overrides_client_credit_for_new_photos()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Okapi.jpg", CommonsImage("Commons photographer", "CC BY 2.0"));
        var lookup = CreateLookup(handler, "upload.wikimedia.org");
        var image = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg",
            Attribution = "Entered photographer",
            LicenseName = "Entered license"
        };

        await lookup.PrepareForSaveAsync([image]);

        Assert.Equal("Commons photographer", image.Attribution);
        Assert.Equal("CC BY 2.0", image.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by/2.0/", image.LicenseUrl);
        Assert.Equal("https://commons.wikimedia.org/wiki/File:Okapi.jpg", image.SourcePageUrl);
    }

    [Fact]
    public async Task Prepare_for_save_resolves_openverse_and_uses_verified_credit()
    {
        var handler = new FixtureHttpHandler();
        handler.Override($"openverse/{Id}", OpenverseImage());
        var lookup = CreateLookup(handler, "live.staticflickr.com");
        var image = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = $"https://openverse.org/image/{Id}",
            Attribution = "Entered attribution",
            SourcePageUrl = "http://example.org/source",
            LicenseName = "Entered licence",
            LicenseUrl = "http://example.org/license"
        };

        var preparedImages = await lookup.PrepareForSaveAsync([image]);

        Assert.Equal("https://live.staticflickr.com/photo.jpg", image.Url);
        Assert.Equal("Photographer Name", image.Attribution);
        Assert.Equal($"https://openverse.org/image/{Id}", image.SourcePageUrl);
        Assert.Equal("CC BY-SA 4.0", image.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by-sa/4.0/", image.LicenseUrl);
        Assert.Equal(Id, Assert.Single(preparedImages).OpenverseId);
    }

    [Fact]
    public async Task Unchanged_legacy_image_keeps_stored_license_and_openverse_id_without_network_access()
    {
        var handler = new FixtureHttpHandler();
        var lookup = CreateLookup(handler, "legacy.example");
        var storedImage = new AnimalImage
        {
            Id = 41,
            Url = "https://legacy.example/photo.jpg?utm_source=old",
            LicenseName = "GNU Free Documentation License",
            LicenseUrl = "https://www.gnu.org/licenses/fdl-1.3.html",
            OpenverseId = Id
        };
        var image = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = "https://legacy.example/photo.jpg?utm_source=edited",
            Attribution = "Edited photographer",
            LicenseName = storedImage.LicenseName
        };

        var prepared = Assert.Single(await lookup.PrepareForSaveAsync([image], [storedImage]));

        Assert.Empty(handler.RequestedUris);
        Assert.Equal(storedImage.Id, prepared.Id);
        Assert.Equal("https://legacy.example/photo.jpg", prepared.Url);
        Assert.Equal("GNU Free Documentation License", prepared.LicenseName);
        Assert.Equal(storedImage.LicenseUrl, prepared.LicenseUrl);
        Assert.Equal(Id, prepared.OpenverseId);
        Assert.Equal("Edited photographer", prepared.Attribution);
    }

    [Fact]
    public async Task Unchanged_image_can_select_only_a_pickable_license_and_cannot_clear_a_legacy_license()
    {
        var storedImage = new AnimalImage
        {
            Id = 41,
            Url = "https://legacy.example/photo.jpg",
            LicenseName = "GNU Free Documentation License",
            LicenseUrl = "https://www.gnu.org/licenses/fdl-1.3.html"
        };
        var lookup = CreateLookup(new FixtureHttpHandler(), "legacy.example");
        var selected = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = storedImage.Url,
            LicenseName = "cc by 4.0",
            LicenseUrl = "https://invalid.example/license"
        };

        var prepared = Assert.Single(await lookup.PrepareForSaveAsync([selected], [storedImage]));

        Assert.Equal("CC BY 4.0", prepared.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by/4.0/", prepared.LicenseUrl);

        selected.LicenseName = null;
        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            lookup.PrepareForSaveAsync([selected], [storedImage]));
        Assert.Equal(400, error.StatusCode);
        Assert.Equal("Photo licence: pick one of the allowed licences.", error.Message);

        selected.LicenseName = "arbitrary";
        error = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            lookup.PrepareForSaveAsync([selected], [storedImage]));
        Assert.Equal(400, error.StatusCode);
        Assert.Equal("Photo licence: pick one of the allowed licences.", error.Message);
    }

    [Fact]
    public async Task Unchanged_photo_with_null_license_stays_null_when_the_client_keeps_it_null()
    {
        var storedImage = new AnimalImage
        {
            Id = 42,
            Url = "https://legacy.example/photo.jpg",
            OpenverseId = Id
        };
        var request = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = storedImage.Url,
            LicenseUrl = "https://example.org/client-license"
        };

        var prepared = Assert.Single(await CreateLookup(new FixtureHttpHandler(), "legacy.example")
            .PrepareForSaveAsync([request], [storedImage]));

        Assert.Null(prepared.LicenseName);
        Assert.Null(prepared.LicenseUrl);
        Assert.Equal(Id, prepared.OpenverseId);
    }

    [Fact]
    public async Task Invalid_openverse_page_is_rejected_before_it_can_be_saved()
    {
        var handler = new FixtureHttpHandler();
        var lookup = CreateLookup(handler, "live.staticflickr.com");
        var images = new[]
        {
            new CreateAnimalImageRequest
            {
                Kind = "unspecified",
                Url = "https://openverse.org/not-an-image/" + Id
            }
        };

        var error = await Assert.ThrowsAsync<ImageCreditLookupException>(() => lookup.PrepareForSaveAsync(images));

        Assert.Equal(400, error.StatusCode);
        Assert.Empty(handler.RequestedKeys);
    }

    private static string CommonsImage(string artist, string licenseName) =>
        CommonsImageJson(artist, licenseName);

    private static string CommonsImageJson(string artist, string licenseName)
    {
        var licenseFamily = licenseName.Contains("ND", StringComparison.OrdinalIgnoreCase)
            || licenseName.Contains("NoDeriv", StringComparison.OrdinalIgnoreCase) ? "by-nd"
            : licenseName.Contains("NC", StringComparison.OrdinalIgnoreCase) ? "by-nc"
            : licenseName.Contains("CC BY-SA", StringComparison.OrdinalIgnoreCase) ? "by-sa"
            : licenseName.Contains("CC BY", StringComparison.OrdinalIgnoreCase) ? "by"
            : string.Empty;
        var versionMatch = System.Text.RegularExpressions.Regex.Match(licenseName, @"\d+\.\d+");
        var version = versionMatch.Success ? versionMatch.Value : "4.0";
        var portMatch = System.Text.RegularExpressions.Regex.Match(licenseName, @"\d+\.\d+\s+(?<port>[a-z]{2})$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var port = portMatch.Success ? portMatch.Groups["port"].Value.ToLowerInvariant() : null;
        var licenseUrl = licenseFamily.Length == 0
            ? string.Empty
            : $"http://creativecommons.org/licenses/{licenseFamily}/{version}/" +
              (port is null ? string.Empty : $"{port}/");
        return $$"""
        {
          "query": {
            "pages": [{
              "imageinfo": [{
                "descriptionurl": "http://commons.wikimedia.org/wiki/File:Okapi.jpg?utm_source=site",
                "extmetadata": {
                  "Artist": { "value": "{{artist}}" },
                  "LicenseShortName": { "value": "{{licenseName}}" },
                  "LicenseUrl": { "value": "{{licenseUrl}}" }
                }
              }]
            }]
          }
        }
        """;
    }
}