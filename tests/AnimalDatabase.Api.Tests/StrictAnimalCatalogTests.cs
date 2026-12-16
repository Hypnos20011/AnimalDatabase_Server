using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class StrictAnimalCatalogTests
{
    [Fact]
    public void Range_area_catalog_contains_the_seventeen_fixed_living_entries()
    {
        Assert.Equal(
        [
            new RangeAreaOption("worldwide", "Worldwide", "worldwide"),
            new RangeAreaOption("africa", "Africa", "continent"),
            new RangeAreaOption("antarctica", "Antarctica", "continent"),
            new RangeAreaOption("asia", "Asia", "continent"),
            new RangeAreaOption("southeast asia", "Southeast Asia", "region"),
            new RangeAreaOption("europe", "Europe", "continent"),
            new RangeAreaOption("north america", "North America", "continent"),
            new RangeAreaOption("south america", "South America", "continent"),
            new RangeAreaOption("australia", "Australia", "region"),
            new RangeAreaOption("new zealand", "New Zealand", "region"),
            new RangeAreaOption("new guinea", "New Guinea", "region"),
            new RangeAreaOption("pacific islands", "Pacific Islands", "region"),
            new RangeAreaOption("atlantic ocean", "Atlantic Ocean", "ocean"),
            new RangeAreaOption("pacific ocean", "Pacific Ocean", "ocean"),
            new RangeAreaOption("indian ocean", "Indian Ocean", "ocean"),
            new RangeAreaOption("arctic ocean", "Arctic Ocean", "ocean"),
            new RangeAreaOption("southern ocean", "Southern Ocean", "ocean")
        ], RangeAreaCatalog.Areas);
        Assert.False(RangeAreaCatalog.IsAllowed("oceania"));
        Assert.True(RangeAreaCatalog.IsAllowed("asia"));
        Assert.True(RangeAreaCatalog.IsAllowed("southeast asia"));
        Assert.Equal(13, RangeAreaCatalog.FossilAreas.Count);
        Assert.True(RangeAreaCatalog.IsFossilAreaAllowed("oceania"));
        Assert.True(RangeAreaCatalog.IsFossilAreaAllowed("asia"));
        Assert.False(RangeAreaCatalog.IsFossilAreaAllowed("australia"));
    }


    [Fact]
    public void Pickable_license_catalog_has_the_expected_order_and_urls()
    {
        Assert.Equal(
        [
            new LicenseCatalogEntry("cc0", "CC0", "https://creativecommons.org/publicdomain/zero/1.0/"),
            new LicenseCatalogEntry("public-domain", "Public domain", null),
            new LicenseCatalogEntry("cc-by-2.0", "CC BY 2.0", "https://creativecommons.org/licenses/by/2.0/"),
            new LicenseCatalogEntry("cc-by-2.5", "CC BY 2.5", "https://creativecommons.org/licenses/by/2.5/"),
            new LicenseCatalogEntry("cc-by-3.0", "CC BY 3.0", "https://creativecommons.org/licenses/by/3.0/"),
            new LicenseCatalogEntry("cc-by-4.0", "CC BY 4.0", "https://creativecommons.org/licenses/by/4.0/"),
            new LicenseCatalogEntry("cc-by-sa-2.0", "CC BY-SA 2.0", "https://creativecommons.org/licenses/by-sa/2.0/"),
            new LicenseCatalogEntry("cc-by-sa-2.5", "CC BY-SA 2.5", "https://creativecommons.org/licenses/by-sa/2.5/"),
            new LicenseCatalogEntry("cc-by-sa-3.0", "CC BY-SA 3.0", "https://creativecommons.org/licenses/by-sa/3.0/"),
            new LicenseCatalogEntry("cc-by-sa-4.0", "CC BY-SA 4.0", "https://creativecommons.org/licenses/by-sa/4.0/"),
            new LicenseCatalogEntry("cc-by-nc-2.0", "CC BY-NC 2.0", "https://creativecommons.org/licenses/by-nc/2.0/"),
            new LicenseCatalogEntry("cc-by-nc-2.5", "CC BY-NC 2.5", "https://creativecommons.org/licenses/by-nc/2.5/"),
            new LicenseCatalogEntry("cc-by-nc-3.0", "CC BY-NC 3.0", "https://creativecommons.org/licenses/by-nc/3.0/"),
            new LicenseCatalogEntry("cc-by-nc-4.0", "CC BY-NC 4.0", "https://creativecommons.org/licenses/by-nc/4.0/"),
            new LicenseCatalogEntry("cc-by-nc-sa-2.0", "CC BY-NC-SA 2.0", "https://creativecommons.org/licenses/by-nc-sa/2.0/"),
            new LicenseCatalogEntry("cc-by-nc-sa-2.5", "CC BY-NC-SA 2.5", "https://creativecommons.org/licenses/by-nc-sa/2.5/"),
            new LicenseCatalogEntry("cc-by-nc-sa-3.0", "CC BY-NC-SA 3.0", "https://creativecommons.org/licenses/by-nc-sa/3.0/"),
            new LicenseCatalogEntry("cc-by-nc-sa-4.0", "CC BY-NC-SA 4.0", "https://creativecommons.org/licenses/by-nc-sa/4.0/")
        ], LicenseCatalog.Pickable);
    }

    [Theory]
    [InlineData("CC BY-SA 4.0", null, "CC BY-SA 4.0")]
    [InlineData("CC BY 2.5", null, "CC BY 2.5")]
    [InlineData("CC BY-NC 2.0", null, "CC BY-NC 2.0")]
    [InlineData("CC BY-NC-SA 2.0", null, "CC BY-NC-SA 2.0")]
    [InlineData("CC-by-sa 3.0", "https://creativecommons.org/licenses/by-sa/3.0/", "CC BY-SA 3.0")]
    [InlineData("CC BY-SA 3.0 de", null, "CC BY-SA 3.0 de")]
    [InlineData("CC0", null, "CC0")]
    [InlineData("CC0", "http://creativecommons.org/publicdomain/zero/2.0/", "CC0")]
    [InlineData("Public domain", null, "Public domain")]
    [InlineData("Public Domain Mark", null, "Public domain")]
    [InlineData("BY-SA", "https://creativecommons.org/licenses/by-sa/4.0/", "CC BY-SA 4.0")]
    [InlineData("BY", "http://creativecommons.org/licenses/by/4.0/", "CC BY 4.0")]
    [InlineData("CC0", "http://creativecommons.org/publicdomain/zero/1.0/", "CC0")]
    [InlineData("PDM", "https://creativecommons.org/publicdomain/mark/1.0/", "Public domain")]
    public void Allowed_license_names_and_urls_return_a_canonical_name(string? name, string? url, string canonicalName)
    {
        var classification = LicenseCatalog.Classify(name, url);

        Assert.True(classification.Allowed);
        Assert.Equal(canonicalName, classification.Name);
        Assert.Null(classification.Reason);
    }

    [Fact]
    public void No_derivatives_name_is_rejected_even_with_a_permissive_license_url()
    {
        var classification = LicenseCatalog.Classify("CC BY-ND 4.0",
            "https://creativecommons.org/licenses/by-sa/4.0/");

        Assert.False(classification.Allowed);
        Assert.Equal(LicenseRejectionReason.NoDerivatives, classification.Reason);
        Assert.Null(classification.Name);
    }

    [Theory]
    [InlineData("CC BY-ND 4.0", LicenseRejectionReason.NoDerivatives)]
    [InlineData("GFDL 1.2", LicenseRejectionReason.NotListed)]
    [InlineData("FAL", LicenseRejectionReason.NotListed)]
    [InlineData("Attribution", LicenseRejectionReason.NotListed)]
    [InlineData("No restrictions", LicenseRejectionReason.NotListed)]
    [InlineData("KOGL Type 1", LicenseRejectionReason.NotListed)]
    [InlineData("Fair use", LicenseRejectionReason.NotListed)]
    [InlineData("non-free", LicenseRejectionReason.NotListed)]
    [InlineData(null, LicenseRejectionReason.Unknown)]
    [InlineData("", LicenseRejectionReason.Unknown)]
    [InlineData("mystery", LicenseRejectionReason.Unknown)]
    public void Disallowed_license_names_return_a_reason(string? name, LicenseRejectionReason reason)
    {
        var classification = LicenseCatalog.Classify(name);

        Assert.False(classification.Allowed);
        Assert.Equal(reason, classification.Reason);
        Assert.Null(classification.Name);
    }


    [Fact]
    public async Task Form_options_are_public_cached_and_contain_the_fixed_lists_without_range_countries()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/form-options");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("public, max-age=3600", response.Headers.CacheControl?.ToString());
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var options = document.RootElement.Deserialize<FormOptionsResponse>(
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(options);
        Assert.Equal(18, options.Licenses.Count);
        Assert.Equal(17, options.RangeAreas.Count);
        Assert.DoesNotContain(options.RangeAreas, area => area.Id == "oceania");
        Assert.Contains(options.RangeAreas, area => area.Id == "asia");
        Assert.Contains(options.RangeAreas, area => area.Id == "southeast asia");
        Assert.Contains(options.RangeAreas, area => area.Id == "australia");
        Assert.Contains(options.RangeAreas, area => area.Id == "new zealand");
        Assert.Contains(options.RangeAreas, area => area.Id == "new guinea");
        Assert.Contains(options.RangeAreas, area => area.Id == "pacific islands");
        Assert.Equal(19, options.HabitatTypes.Count);
        Assert.Equal(HabitatTypeCatalog.Allowed, options.HabitatTypes);
        Assert.Equal(10, options.MaxImages);
        Assert.Equal(5, options.MaxHabitatTypes);
        Assert.Equal(12, options.MaxRangeAreas);
        foreach (var field in new[]
                 { "licenses", "rangeAreas", "habitatTypes", "maxImages", "maxHabitatTypes", "maxRangeAreas" })
        {
            Assert.True(document.RootElement.TryGetProperty(field, out _), $"Missing form-options field {field}.");
        }

        Assert.False(document.RootElement.TryGetProperty("countries", out _));
        Assert.False(document.RootElement.TryGetProperty("maxRangeCountries", out _));
    }

    private sealed record FormOptionsResponse(
        List<LicenseCatalogEntry> Licenses,
        List<RangeAreaOption> RangeAreas,
        List<string> HabitatTypes,
        int MaxImages,
        int MaxHabitatTypes,
        int MaxRangeAreas);
}