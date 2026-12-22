using System.Net;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Hosting;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;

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
    [InlineData("/animals", false, 0)]
    [InlineData("/animals/12/edit", false, 0)]
    [InlineData("/animals/abc", false, 0)]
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

    private sealed class PreviewAnimalRepository : IAnimalRepository
    {
        public Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer) => Task.FromResult<IReadOnlyList<Animal>>([]);

        public Task<Animal?> GetByIdAsync(int id, Role? viewer) =>
            Task.FromResult<Animal?>(id == 12
                ? new Animal
                {
                    Id = 12,
                    CommonName = "Okapi",
                    ScientificName = "Okapia johnstoni",
                    Profile = "A forest giraffe with zebra stripes on its legs.",
                    ThumbnailUrl = "https://example.test/okapi.webp"
                }
                : null);

        public Task<IReadOnlyList<string>> GetEndemicPlacesAsync() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<bool> IsVisibleAsync(int id, Role? viewer) => Task.FromResult(id == 12);
        public Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer) =>
            Task.FromResult<IReadOnlyList<AnimalImage>>([]);
        public Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyDictionary<string, UsedOnAnimal>> FindUsedImagesAsync(
            IReadOnlySet<string> identityKeys, Role? viewer, int? excludedAnimalId = null) =>
            Task.FromResult<IReadOnlyDictionary<string, UsedOnAnimal>>(new Dictionary<string, UsedOnAnimal>());
        public Task<AnimalCreateResult> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role submitter) => throw new NotSupportedException();
        public Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request,
            IReadOnlyList<AnimalImage> images, Role editor) => throw new NotSupportedException();
        public Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<Animal>> GetPendingAsync() => Task.FromResult<IReadOnlyList<Animal>>([]);
        public Task<AnimalReviewResult> ApproveAsync(int id) => throw new NotSupportedException();
        public Task<AnimalReviewResult> RejectAsync(int id, string? note) => throw new NotSupportedException();
    }
}
