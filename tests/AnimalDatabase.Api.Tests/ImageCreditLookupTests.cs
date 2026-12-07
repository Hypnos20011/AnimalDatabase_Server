using System.Net;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Tests;

public class ImageCreditLookupTests
{
    private const string Id = "550e8400-e29b-41d4-a716-446655440000";

    private static ImageCreditLookup CreateLookup(FixtureHttpHandler handler, params string[] allowedHosts)
    {
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.openverse.org/") };
        return new ImageCreditLookup(client, new MediaSettings { AllowedHosts = allowedHosts });
    }

    private static string OpenverseImage(string license = "by-sa", string url = "http://live.staticflickr.com/photo.jpg") =>
        $$"""
        {
          "url": "{{url}}",
          "creator": "  Photographer   Name ",
          "attribution": "Long Openverse attribution with a licence sentence",
          "foreign_landing_url": "http://openverse.org/image/{{Id}}",
          "license": "{{license}}",
          "license_version": "4.0",
          "license_url": "http://creativecommons.org/licenses/by-sa/4.0/"
        }
        """;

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
        Assert.Equal("This licence (unknown) is not supported.", unknown.Message);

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
    public async Task Openverse_redirects_and_rate_limits_are_reported_as_bad_gateway()
    {
        var redirectHandler = new FixtureHttpHandler();
        redirectHandler.FailNext($"openverse/{Id}", HttpStatusCode.Redirect);
        var redirect = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(redirectHandler, "live.staticflickr.com").LookupAsync(Id));
        Assert.Equal(502, redirect.StatusCode);
        Assert.Contains("redirect", redirect.Message);

        var rateLimitHandler = new FixtureHttpHandler();
        rateLimitHandler.FailNext($"openverse/{Id}", HttpStatusCode.TooManyRequests);
        var rateLimit = await Assert.ThrowsAsync<ImageCreditLookupException>(() =>
            CreateLookup(rateLimitHandler, "live.staticflickr.com").LookupAsync(Id));
        Assert.Equal(502, rateLimit.StatusCode);
        Assert.Contains("rate limiting", rateLimit.Message);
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
        Assert.Equal(ImageCreditLookup.NoDerivativesMessage, error.Message);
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
    public async Task Wikimedia_autofill_does_not_replace_preexisting_values()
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

        Assert.Equal("Entered photographer", image.Attribution);
        Assert.Equal("Entered license", image.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by-sa/4.0/", image.LicenseUrl);
        Assert.Equal("https://commons.wikimedia.org/wiki/File:Okapi.jpg", image.SourcePageUrl);
    }

    [Fact]
    public async Task Prepare_for_save_resolves_openverse_and_preserves_user_credit_fields()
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

        await lookup.PrepareForSaveAsync([image]);

        Assert.Equal("https://live.staticflickr.com/photo.jpg", image.Url);
        Assert.Equal("Entered attribution", image.Attribution);
        Assert.Equal("https://example.org/source", image.SourcePageUrl);
        Assert.Equal("Entered licence", image.LicenseName);
        Assert.Equal("https://example.org/license", image.LicenseUrl);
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
        $$"""
        {
          "query": {
            "pages": [{
              "imageinfo": [{
                "descriptionurl": "http://commons.wikimedia.org/wiki/File:Okapi.jpg?utm_source=site",
                "extmetadata": {
                  "Artist": { "value": "{{artist}}" },
                  "LicenseShortName": { "value": "{{licenseName}}" },
                  "LicenseUrl": { "value": "http://creativecommons.org/licenses/by-sa/4.0/" }
                }
              }]
            }]
          }
        }
        """;
}