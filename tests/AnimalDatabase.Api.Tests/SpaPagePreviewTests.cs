using System.Net;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Hosting;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AnimalDatabase.Api.Tests;

public sealed class SpaPagePreviewTests
{
    private const string IndexHtml = """
        <!doctype html>
        <html>
          <head>
            <title>Unusual Animals</title>
            <meta
              name="description"
              content="A browsable index of the weirdest and most wonderful animals on Earth, from the axolotl to the blobfish."
            />
            <meta property="og:title" content="Unusual Animals" />
            <meta property="og:description" content="A browsable index of the weirdest and most wonderful animals on Earth, from the axolotl to the blobfish." />
            <meta property="og:url" content="https://unusualanimals.duckdns.org/" />
            <meta property="og:image" content="https://unusualanimals.duckdns.org/og-image.png" />
            <meta property="og:image:width" content="1200" />
            <meta property="og:image:height" content="630" />
            <meta property="og:image:alt" content="Unusual Animals: a browsable index of the weirdest and most wonderful animals on Earth" />
            <meta name="twitter:card" content="summary_large_image" />
          </head>
          <body><app-root>spa-index</app-root></body>
        </html>
        """;

    [Theory]
    [InlineData("/animals/12", true, 12)]
    [InlineData("/animals/12/", true, 12)]
    [InlineData("/Animals/12", true, 12)]
    [InlineData("/animals", false, 0)]
    [InlineData("/animals/12/edit", false, 0)]
    [InlineData("/animals/abc", false, 0)]
    [InlineData("/animals/999999999999", false, 0)]
    public void Animal_detail_paths_are_detected(string path, bool expected, int expectedId)
    {
        var matched = SpaPagePreview.TryGetAnimalId(path, out var id);

        Assert.Equal(expected, matched);
        Assert.Equal(expectedId, id);
    }

    [Fact]
    public void Apply_rewrites_title_description_and_share_tags()
    {
        var html = SpaPagePreview.Apply(
            IndexHtml,
            new PagePreview(
                "Okapi · Unusual Animals",
                "A forest giraffe with zebra stripes.",
                "https://example.test/animals/12",
                "https://example.test/media/okapi.webp",
                "Okapi (Okapia johnstoni)"));

        Assert.Contains("<title>Okapi · Unusual Animals</title>", html);
        Assert.Contains("name=\"description\" content=\"A forest giraffe with zebra stripes.\"", html);
        Assert.Contains("property=\"og:title\" content=\"Okapi · Unusual Animals\"", html);
        Assert.Contains("property=\"og:url\" content=\"https://example.test/animals/12\"", html);
        Assert.Contains("property=\"og:image\" content=\"https://example.test/media/okapi.webp\"", html);
        Assert.Contains("property=\"og:image:alt\" content=\"Okapi (Okapia johnstoni)\"", html);
        Assert.DoesNotContain("og:image:width", html);
        Assert.DoesNotContain("og:image:height", html);
        Assert.DoesNotContain("<title>Unusual Animals</title>", html);
    }

    [Fact]
    public void Apply_keeps_the_site_image_size_when_the_preview_uses_the_site_image()
    {
        var html = SpaPagePreview.Apply(
            IndexHtml,
            new PagePreview(
                "Okapi · Unusual Animals",
                "Okapi on Unusual Animals.",
                "https://example.test/animals/12",
                "https://example.test/og-image.png",
                "Okapi",
                SpaPagePreview.SiteImageWidth,
                SpaPagePreview.SiteImageHeight));

        Assert.Contains("property=\"og:image:width\" content=\"1200\"", html);
        Assert.Contains("property=\"og:image:height\" content=\"630\"", html);
    }

    [Fact]
    public void Apply_rewrites_multiline_tags_from_the_site_index()
    {
        const string html = """
            <title>Unusual Animals</title>
            <meta
              name="description"
              content="site description"
            />
            <meta property="og:title" content="Unusual Animals" />
            <meta
              property="og:description"
              content="site description"
            />
            <meta property="og:url" content="https://unusualanimals.duckdns.org/" />
            <meta property="og:image" content="https://unusualanimals.duckdns.org/og-image.png" />
            <meta
              property="og:image:alt"
              content="site image"
            />
            """;

        var updated = SpaPagePreview.Apply(
            html,
            new PagePreview(
                "Okapi · Unusual Animals",
                "A forest giraffe with zebra stripes.",
                "https://example.test/animals/12",
                "https://example.test/media/okapi.webp",
                "Okapi (Okapia johnstoni)"));

        Assert.Contains("<title>Okapi · Unusual Animals</title>", updated);
        Assert.Contains("name=\"description\" content=\"A forest giraffe with zebra stripes.\"", updated);
        Assert.Contains("property=\"og:title\" content=\"Okapi · Unusual Animals\"", updated);
        Assert.Contains("property=\"og:description\" content=\"A forest giraffe with zebra stripes.\"", updated);
        Assert.Contains("property=\"og:url\" content=\"https://example.test/animals/12\"", updated);
        Assert.Contains("property=\"og:image\" content=\"https://example.test/media/okapi.webp\"", updated);
        Assert.Contains("property=\"og:image:alt\" content=\"Okapi (Okapia johnstoni)\"", updated);
        Assert.DoesNotContain("site description", updated);
    }

    [Fact]
    public void Apply_encodes_html_in_the_animal_name()
    {
        var html = SpaPagePreview.Apply(
            IndexHtml,
            new PagePreview(
                "A <script> · Unusual Animals",
                "Safe & sound",
                "https://example.test/animals/1",
                "https://example.test/og-image.png",
                "A <script>"));

        Assert.Contains("<title>A &lt;script&gt; · Unusual Animals</title>", html);
        Assert.Contains("content=\"Safe &amp; sound\"", html);
        Assert.DoesNotContain("<script>", html);
    }

    [Fact]
    public void Apply_keeps_dollar_signs_in_animal_text()
    {
        var html = SpaPagePreview.Apply(
            IndexHtml,
            new PagePreview(
                "Cost $& more · Unusual Animals",
                "Price $0 and $'",
                "https://example.test/animals/1",
                "https://example.test/og-image.png",
                "Cost $& more"));

        Assert.Contains("<title>Cost $&amp; more · Unusual Animals</title>", html);
        Assert.Contains("content=\"Price $0 and $'\"", html);
        Assert.Contains("<body><app-root>spa-index</app-root></body>", html);
    }

    [Fact]
    public void Apply_encodes_quotes_in_attribute_values()
    {
        var html = SpaPagePreview.Apply(
            IndexHtml,
            new PagePreview(
                "The \"star-nosed\" mole · Unusual Animals",
                "A mole with a \"star\" of feelers.",
                "https://example.test/animals/1",
                "https://example.test/media/mole.webp?name=\"star\"",
                "Star-nosed mole"));

        Assert.Contains("<title>The &quot;star-nosed&quot; mole · Unusual Animals</title>", html);
        Assert.Contains("content=\"A mole with a &quot;star&quot; of feelers.\"", html);
        Assert.Contains("content=\"https://example.test/media/mole.webp?name=&quot;star&quot;\"", html);
        Assert.DoesNotContain("content=\"A mole with a \"star\"", html);
    }

    [Fact]
    public void ForAnimal_prefers_the_media_thumbnail_and_absolutizes_relative_photos()
    {
        var preview = SpaPagePreview.ForAnimal(
            PreviewRequest(),
            new Animal
            {
                Id = 12,
                CommonName = "  Okapi  ",
                ScientificName = " Okapia johnstoni ",
                Profile = "A forest\n\ngiraffe   with stripes.",
                ThumbnailUrl = "https://example.test/legacy-okapi.webp",
                Thumbnail = new MediaPresentation { Src = "/media/okapi.webp" }
            });

        Assert.Equal("Okapi · Unusual Animals", preview.Title);
        Assert.Equal("A forest giraffe with stripes.", preview.Description);
        Assert.Equal("https://example.test/animals/12", preview.Url);
        Assert.Equal("https://example.test/media/okapi.webp", preview.Image);
        Assert.Equal("Okapi (Okapia johnstoni)", preview.ImageAlt);
        Assert.Null(preview.ImageWidth);
        Assert.Null(preview.ImageHeight);
    }

    [Fact]
    public void ForAnimal_falls_back_to_the_site_image_when_the_animal_has_no_photo()
    {
        var preview = SpaPagePreview.ForAnimal(
            PreviewRequest(),
            new Animal
            {
                Id = 7,
                CommonName = "Aye-aye",
                ScientificName = "Daubentonia madagascariensis",
                Profile = "   "
            });

        Assert.Equal("Aye-aye (Daubentonia madagascariensis) on Unusual Animals.", preview.Description);
        Assert.Equal("https://example.test/og-image.png", preview.Image);
        Assert.Equal(SpaPagePreview.SiteImageWidth, preview.ImageWidth);
        Assert.Equal(SpaPagePreview.SiteImageHeight, preview.ImageHeight);
    }

    [Fact]
    public void ForAnimal_truncates_long_profiles_and_uses_the_site_title_when_the_name_is_blank()
    {
        var profile = new string('a', 150) + " extra words that push this description past the preview limit.";
        var preview = SpaPagePreview.ForAnimal(
            PreviewRequest(),
            new Animal
            {
                Id = 3,
                CommonName = " ",
                Profile = profile,
                ThumbnailUrl = "media/blobfish.webp"
            });

        Assert.Equal("Unusual Animals · Unusual Animals", preview.Title);
        Assert.Equal(profile[..157].TrimEnd() + "...", preview.Description);
        Assert.True(preview.Description.Length <= 160);
        Assert.EndsWith("...", preview.Description);
        Assert.DoesNotContain(profile, preview.Description);
        Assert.Equal("https://example.test/media/blobfish.webp", preview.Image);
        Assert.Equal("Unusual Animals", preview.ImageAlt);
    }

    [Fact]
    public void ForAnimal_uses_a_plain_site_description_when_profile_and_scientific_name_are_blank()
    {
        var preview = SpaPagePreview.ForAnimal(
            PreviewRequest(),
            new Animal
            {
                Id = 4,
                CommonName = "Okapi",
                ScientificName = "  ",
                Profile = " "
            });

        Assert.Equal("Okapi on Unusual Animals.", preview.Description);
        Assert.Equal("Okapi", preview.ImageAlt);
    }

    [Fact]
    public void ForAnimal_falls_back_to_the_thumbnail_url_when_the_media_src_is_blank()
    {
        var preview = SpaPagePreview.ForAnimal(
            PreviewRequest(),
            new Animal
            {
                Id = 12,
                CommonName = "Okapi",
                ThumbnailUrl = "/media/okapi.webp",
                Thumbnail = new MediaPresentation { Src = "  " }
            });

        Assert.Equal("https://example.test/media/okapi.webp", preview.Image);
        Assert.Null(preview.ImageWidth);
        Assert.Null(preview.ImageHeight);
    }

    [Fact]
    public async Task RenderAsync_rethrows_when_the_request_is_aborted()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var repository = new CancelledPreviewAnimalRepository();
        var context = PreviewRequest(repository);
        context.RequestAborted = cancellation.Token;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SpaPagePreview.RenderAsync(context, IndexHtml));
        Assert.Equal(1, repository.LookupCalls);
    }

    [Fact]
    public async Task RenderAsync_keeps_the_site_preview_when_lookup_cancels_without_an_aborted_request()
    {
        var repository = new CancelledPreviewAnimalRepository();
        var context = PreviewRequest(repository);

        var html = await SpaPagePreview.RenderAsync(context, IndexHtml);

        Assert.Equal(IndexHtml, html);
        Assert.Equal(1, repository.LookupCalls);
    }

    private static DefaultHttpContext PreviewRequest(IAnimalRepository? repository = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("example.test");
        context.Request.Path = "/animals/12";
        if (repository is not null)
        {
            context.RequestServices = new ServiceCollection()
                .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
                .AddSingleton<IAnimalRepository>(repository)
                .BuildServiceProvider();
        }

        return context;
    }

    private sealed class CancelledPreviewAnimalRepository : IAnimalRepository
    {
        public Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Animal>>([]);
        public Task<PagedResult<Animal>> GetPageAsync(Role? viewer, int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<Animal>.Create([], page, pageSize, 0));

        public Task<Animal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken = default)
        {
            LookupCalls++;
            throw new OperationCanceledException(cancellationToken);
        }

        public int LookupCalls { get; private set; }

        public Task<IReadOnlyList<string>> GetEndemicPlacesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
        public Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AnimalImage>>([]);
        public Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyDictionary<string, UsedOnAnimal>> FindUsedImagesAsync(
            IReadOnlySet<string> identityKeys, Role? viewer, int? excludedAnimalId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, UsedOnAnimal>>(new Dictionary<string, UsedOnAnimal>());
        public Task<AnimalCreateResult> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role submitter, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request,
            IReadOnlyList<AnimalImage> images, Role editor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<Animal>> GetPendingAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Animal>>([]);
        public Task<PagedResult<Animal>> GetPendingPageAsync(int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<Animal>.Create([], page, pageSize, 0));
        public Task<AnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalReviewResult> RejectAsync(int id, string? note,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

public sealed class SpaAnimalPreviewHostingTests : IDisposable
{
    private const string IndexMarker = "<app-root>spa-index</app-root>";
    private readonly string _root;

    public SpaAnimalPreviewHostingTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "adb-spa-preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        File.WriteAllText(
            Path.Combine(_root, "index.html"),
            """
            <!doctype html>
            <html>
              <head>
                <title>Unusual Animals</title>
                <meta name="description" content="A browsable index of the weirdest and most wonderful animals on Earth, from the axolotl to the blobfish." />
                <meta property="og:title" content="Unusual Animals" />
                <meta property="og:description" content="A browsable index of the weirdest and most wonderful animals on Earth, from the axolotl to the blobfish." />
                <meta property="og:url" content="https://unusualanimals.duckdns.org/" />
                <meta property="og:image" content="https://unusualanimals.duckdns.org/og-image.png" />
                <meta property="og:image:width" content="1200" />
                <meta property="og:image:height" content="630" />
                <meta property="og:image:alt" content="Unusual Animals: a browsable index of the weirdest and most wonderful animals on Earth" />
              </head>
              <body><app-root>spa-index</app-root></body>
            </html>
            """);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Animal_detail_html_uses_the_animal_name_profile_and_photo()
    {
        using var factory = new ApiFactory(
            "Production",
            new() { ["Spa:RootPath"] = _root },
            animalRepository: new PreviewAnimalRepository());
        var client = factory.CreateClient();

        var body = await client.GetStringAsync("/animals/12");

        Assert.Contains(IndexMarker, body);
        Assert.Contains("<title>Okapi · Unusual Animals</title>", body);
        Assert.Contains("A forest giraffe with zebra stripes on its legs.", body);
        Assert.Contains("property=\"og:title\" content=\"Okapi · Unusual Animals\"", body);
        Assert.Contains("/animals/12", body);
        Assert.Contains("https://example.test/okapi.webp", body);
        Assert.DoesNotContain("og:image:width", body);
        Assert.DoesNotContain("og:image:height", body);
    }

    [Fact]
    public async Task Missing_animals_keep_the_site_preview()
    {
        using var factory = new ApiFactory("Production", new() { ["Spa:RootPath"] = _root });
        var client = factory.CreateClient();

        var body = await client.GetStringAsync("/animals/12");

        Assert.Contains("<title>Unusual Animals</title>", body);
        Assert.Contains("property=\"og:image:width\" content=\"1200\"", body);
        Assert.Contains("property=\"og:image:height\" content=\"630\"", body);
        Assert.DoesNotContain("Okapi · Unusual Animals", body);
    }

    [Fact]
    public async Task Animals_hidden_from_anonymous_viewers_keep_the_site_preview()
    {
        using var factory = new ApiFactory(
            "Production",
            new() { ["Spa:RootPath"] = _root },
            animalRepository: new PendingPreviewAnimalRepository());
        var client = factory.CreateClient();

        var body = await client.GetStringAsync("/animals/12");

        Assert.Contains(IndexMarker, body);
        Assert.Contains("<title>Unusual Animals</title>", body);
        Assert.Contains("property=\"og:image:width\" content=\"1200\"", body);
        Assert.DoesNotContain("Okapi · Unusual Animals", body);
        Assert.DoesNotContain("https://example.test/okapi.webp", body);
    }

    [Theory]
    [InlineData(ApiFactory.TesterKey)]
    [InlineData(ApiFactory.TestKey)]
    public async Task Testers_and_admins_see_previews_for_pending_animals(string key)
    {
        using var factory = new ApiFactory(
            "Production",
            new() { ["Spa:RootPath"] = _root },
            animalRepository: new PendingPreviewAnimalRepository());
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/animals/12");
        request.Headers.Add(AdminKey.HeaderName, key);

        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<title>Okapi · Unusual Animals</title>", body);
        Assert.Contains("https://example.test/okapi.webp", body);
        Assert.DoesNotContain("og:image:width", body);
    }

    [Fact]
    public async Task Preview_lookup_failures_keep_the_site_preview()
    {
        using var factory = new ApiFactory(
            "Production",
            new() { ["Spa:RootPath"] = _root },
            animalRepository: new ThrowingPreviewAnimalRepository());
        var client = factory.CreateClient();

        using var response = await client.GetAsync("/animals/12");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(IndexMarker, body);
        Assert.Contains("<title>Unusual Animals</title>", body);
        Assert.DoesNotContain("Okapi · Unusual Animals", body);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/animals")]
    [InlineData("/animals/12/edit")]
    public async Task Non_detail_pages_keep_the_site_preview(string path)
    {
        using var factory = new ApiFactory(
            "Production",
            new() { ["Spa:RootPath"] = _root },
            animalRepository: new PreviewAnimalRepository());
        var client = factory.CreateClient();

        var body = await client.GetStringAsync(path);

        Assert.Contains(IndexMarker, body);
        Assert.Contains("<title>Unusual Animals</title>", body);
        Assert.DoesNotContain("Okapi · Unusual Animals", body);
    }

    [Fact]
    public async Task Trailing_slash_detail_links_still_use_the_animal_preview()
    {
        using var factory = new ApiFactory(
            "Production",
            new() { ["Spa:RootPath"] = _root },
            animalRepository: new PreviewAnimalRepository());
        var client = factory.CreateClient();

        var body = await client.GetStringAsync("/animals/12/");

        Assert.Contains("<title>Okapi · Unusual Animals</title>", body);
        Assert.Contains("https://example.test/okapi.webp", body);
    }

    [Fact]
    public async Task Query_string_detail_links_still_use_the_animal_preview()
    {
        using var factory = new ApiFactory(
            "Production",
            new() { ["Spa:RootPath"] = _root },
            animalRepository: new PreviewAnimalRepository());
        var client = factory.CreateClient();

        var body = await client.GetStringAsync("/animals/12?utm_source=share");

        Assert.Contains("<title>Okapi · Unusual Animals</title>", body);
        Assert.Contains("https://example.test/okapi.webp", body);
        Assert.Contains("property=\"og:url\" content=\"http://localhost/animals/12\"", body);
    }

    [Fact]
    public async Task Rewritten_animal_pages_stay_uncached_html()
    {
        using var factory = new ApiFactory(
            "Production",
            new() { ["Spa:RootPath"] = _root },
            animalRepository: new PreviewAnimalRepository());
        var client = factory.CreateClient();

        using var response = await client.GetAsync("/animals/12");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        Assert.Contains("<title>Okapi · Unusual Animals</title>", body);
    }

    private static Animal Okapi() => new()
    {
        Id = 12,
        CommonName = "Okapi",
        ScientificName = "Okapia johnstoni",
        Profile = "A forest giraffe with zebra stripes on its legs.",
        ThumbnailUrl = "https://example.test/okapi.webp"
    };

    private sealed class PreviewAnimalRepository : IAnimalRepository
    {
        public Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Animal>>([]);
        public Task<PagedResult<Animal>> GetPageAsync(Role? viewer, int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<Animal>.Create([], page, pageSize, 0));

        public Task<Animal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult(id == 12 ? Okapi() : null);

        public Task<IReadOnlyList<string>> GetEndemicPlacesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult(id == 12);
        public Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AnimalImage>>([]);
        public Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyDictionary<string, UsedOnAnimal>> FindUsedImagesAsync(
            IReadOnlySet<string> identityKeys, Role? viewer, int? excludedAnimalId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, UsedOnAnimal>>(new Dictionary<string, UsedOnAnimal>());
        public Task<AnimalCreateResult> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role submitter, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request,
            IReadOnlyList<AnimalImage> images, Role editor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<Animal>> GetPendingAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Animal>>([]);
        public Task<PagedResult<Animal>> GetPendingPageAsync(int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<Animal>.Create([], page, pageSize, 0));
        public Task<AnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalReviewResult> RejectAsync(int id, string? note,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class PendingPreviewAnimalRepository : IAnimalRepository
    {
        public Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Animal>>([]);
        public Task<PagedResult<Animal>> GetPageAsync(Role? viewer, int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<Animal>.Create([], page, pageSize, 0));

        public Task<Animal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult(id == 12 && viewer is Role.Tester or Role.Admin ? Okapi() : null);

        public Task<IReadOnlyList<string>> GetEndemicPlacesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult(id == 12 && viewer is Role.Tester or Role.Admin);
        public Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AnimalImage>>([]);
        public Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyDictionary<string, UsedOnAnimal>> FindUsedImagesAsync(
            IReadOnlySet<string> identityKeys, Role? viewer, int? excludedAnimalId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, UsedOnAnimal>>(new Dictionary<string, UsedOnAnimal>());
        public Task<AnimalCreateResult> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role submitter, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request,
            IReadOnlyList<AnimalImage> images, Role editor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<Animal>> GetPendingAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Animal>>([]);
        public Task<PagedResult<Animal>> GetPendingPageAsync(int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<Animal>.Create([], page, pageSize, 0));
        public Task<AnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalReviewResult> RejectAsync(int id, string? note,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class ThrowingPreviewAnimalRepository : IAnimalRepository
    {
        public Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Animal>>([]);
        public Task<PagedResult<Animal>> GetPageAsync(Role? viewer, int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<Animal>.Create([], page, pageSize, 0));

        public Task<Animal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Animal lookup failed.");

        public Task<IReadOnlyList<string>> GetEndemicPlacesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
        public Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AnimalImage>>([]);
        public Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyDictionary<string, UsedOnAnimal>> FindUsedImagesAsync(
            IReadOnlySet<string> identityKeys, Role? viewer, int? excludedAnimalId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, UsedOnAnimal>>(new Dictionary<string, UsedOnAnimal>());
        public Task<AnimalCreateResult> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role submitter, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request,
            IReadOnlyList<AnimalImage> images, Role editor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<Animal>> GetPendingAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Animal>>([]);
        public Task<PagedResult<Animal>> GetPendingPageAsync(int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<Animal>.Create([], page, pageSize, 0));
        public Task<AnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalReviewResult> RejectAsync(int id, string? note,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
