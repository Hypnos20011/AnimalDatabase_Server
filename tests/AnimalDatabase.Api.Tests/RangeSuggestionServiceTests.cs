using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Tests;

public class RangeSuggestionServiceTests
{
    [Fact]
    public async Task Iucn_uses_only_native_extant_iso_country_locations_and_adds_fao_ocean_area()
    {
        var iucn = new FakeIucnRedListClient();
        iucn.AssessmentResults.Enqueue(new IucnApiResult<IucnAssessmentRangeData>(IucnApiOutcome.Found,
            new IucnAssessmentRangeData(761234, 2021, "https://iucn.example/assessment/761234",
            [
                new IucnAssessmentLocation(true, "Native", "Extant", "NG", "Nigeria"),
                new IucnAssessmentLocation(false, "Introduced", "Extant", "DE", "Germany"),
                new IucnAssessmentLocation(false, "Native", "Possibly Extant", "KE", "Kenya"),
                new IucnAssessmentLocation(false, "Native", "Extinct", "FR", "France"),
                new IucnAssessmentLocation(false, "Native", "Extant", "NG-1", "Niger State")
            ], [new IucnFaoArea("21", "Atlantic Ocean")])));
        var store = new FakeRangeDatasetStore();
        var handler = new FixtureHttpHandler();
        var service = CreateService(handler, iucn, store);
        var import = new WikipediaImportResult
        {
            ScientificName = "Orycteropus afer",
            TaxonomicClass = "mammal",
            IucnAssessmentId = 761234,
            IucnRedListVersion = "2026-2"
        };

        var result = await service.GetSuggestionAsync(import, true);

        Assert.Equal(["Nigeria"], result.Suggestion!.Countries);
        Assert.Equal(1, result.Suggestion.CountryCount);
        Assert.Equal(RangeKindCatalog.EndemicTo, result.Suggestion.SuggestedRangeKind);
        Assert.Equal("https://iucn.example/assessment/761234", result.Suggestion.SourceUrl);
        Assert.Contains("africa", result.Suggestion.Areas);
        Assert.Contains("atlantic ocean", result.Suggestion.Areas);
        Assert.Contains("2021", result.Suggestion.Detail);
        Assert.Equal("IUCN 2026. IUCN Red List of Threatened Species. Version 2026-2 <www.iucnredlist.org>",
            result.Suggestion.Attribution!.Citation);
        Assert.True(result.Suggestion.Attribution.NonCommercialOnly);
        Assert.Contains(result.Suggestion.Warnings, warning => warning.Contains("1 IUCN locations below country level"));
        Assert.Equal([761234], iucn.AssessmentIds);
        Assert.Empty(store.RequestedDatasetKeys);
        Assert.Equal("found", Assert.Single(result.SourcesTried).Outcome);

        var cachedResult = await service.GetSuggestionAsync(import, true);

        Assert.Equal(["Nigeria"], cachedResult.Suggestion!.Countries);
        Assert.Equal([761234], iucn.AssessmentIds);
    }

    [Fact]
    public async Task Missing_iucn_token_falls_back_to_the_first_matching_class_dataset()
    {
        var handler = new FixtureHttpHandler();
        var iucn = new FakeIucnRedListClient();
        var store = new FakeRangeDatasetStore();
        store.Matches["mdd"] = new RangeDatasetMatch("mdd", "MDD", "https://mdd.example/species",
            "CC BY 4.0", "https://creativecommons.org/licenses/by/4.0/", "MDD citation", false,
            [new RangeDatasetCountry("Namibia", "NA"), new RangeDatasetCountry("Cote d'Ivoire", null),
                new RangeDatasetCountry("Unknown Country", null)]);
        var service = CreateService(handler, iucn, store);

        var result = await service.GetSuggestionAsync(new WikipediaImportResult
        {
            ScientificName = "Panthera leo",
            TaxonomicClass = "mammal"
        }, false);

        Assert.Equal(["Côte d'Ivoire", "Namibia", "Unknown Country"], result.Suggestion!.Countries);
        Assert.Equal(3, result.Suggestion.CountryCount);
        Assert.Equal("mdd", result.Suggestion.DatasetKey);
        Assert.Equal(RangeKindCatalog.EndemicTo, result.Suggestion.SuggestedRangeKind);
        Assert.Contains(result.Suggestion.Warnings, warning => warning.Contains("1 country names"));
        Assert.Equal(["mdd"], store.RequestedDatasetKeys);
        Assert.Equal(["iucn", "mdd"], result.SourcesTried.Select(source => source.Source));
        Assert.Equal("not_applicable", result.SourcesTried[0].Outcome);
        Assert.Empty(iucn.AssessmentIds);
        Assert.Empty(handler.RequestedUris);
    }

    [Fact]
    public async Task Fishbase_wins_before_sealifebase_and_the_country_lists_are_not_merged()
    {
        var handler = new FixtureHttpHandler();
        var iucn = new FakeIucnRedListClient();
        var store = new FakeRangeDatasetStore();
        store.Matches["fishbase_range"] = new RangeDatasetMatch("fishbase_range", "FishBase",
            "https://fishbase.example/species", "CC BY-NC 4.0", "https://creativecommons.org/licenses/by-nc/4.0/",
            "FishBase citation", true, [new RangeDatasetCountry("Uganda", "UG")]);
        store.Matches["sealifebase_range"] = new RangeDatasetMatch("sealifebase_range", "SeaLifeBase",
            "https://sealifebase.example/species", "CC BY-NC 4.0", "https://creativecommons.org/licenses/by-nc/4.0/",
            "SeaLifeBase citation", true, [new RangeDatasetCountry("Canada", "CA")]);
        var service = CreateService(handler, iucn, store);

        var result = await service.GetSuggestionAsync(new WikipediaImportResult
        {
            ScientificName = "Lates niloticus",
            TaxonomicClass = "fish"
        }, false);

        Assert.Equal(["Uganda"], result.Suggestion!.Countries);
        Assert.Equal("fishbase_range", result.Suggestion.DatasetKey);
        Assert.Equal(["fishbase_range"], store.RequestedDatasetKeys);
        Assert.Equal(["iucn", "fishbase_range"], result.SourcesTried.Select(source => source.Source));
        Assert.Empty(handler.RequestedUris);
    }

    [Fact]
    public async Task Amphibians_skip_the_blocked_site_and_return_no_suggestion_for_a_nonexact_gbif_match()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("gbif-match/Amphibian_test",
            """{"matchType":"HIGHERRANK","status":"ACCEPTED","usageKey":999}""");
        var service = CreateService(handler, new FakeIucnRedListClient(), new FakeRangeDatasetStore());

        var result = await service.GetSuggestionAsync(new WikipediaImportResult
        {
            ScientificName = "Amphibian test",
            TaxonomicClass = "amphibian"
        }, false);

        Assert.Null(result.Suggestion);
        Assert.Equal(["iucn", "amphibiaweb", "gbif"],
            result.SourcesTried.Select(source => source.Source));
        Assert.Equal("skipped", result.SourcesTried[1].Outcome);
        Assert.Equal("not available for automated access", result.SourcesTried[1].Reason);
        Assert.Equal("nothing", result.SourcesTried[2].Outcome);
        Assert.Empty(handler.MissingKeys);
    }

    [Fact]
    public async Task Large_country_lists_keep_every_country_and_do_not_create_ready_text()
    {
        var store = new FakeRangeDatasetStore();
        store.Matches["mdd"] = new RangeDatasetMatch("mdd", "MDD", "https://mdd.example/species",
            "CC BY 4.0", "https://creativecommons.org/licenses/by/4.0/", "MDD citation", false,
            [new RangeDatasetCountry("United States", "US"), new RangeDatasetCountry("Canada", "CA"),
                new RangeDatasetCountry("Mexico", "MX"), new RangeDatasetCountry("Brazil", "BR"),
                new RangeDatasetCountry("France", "FR"), new RangeDatasetCountry("South Africa", "ZA"),
                new RangeDatasetCountry("India", "IN"), new RangeDatasetCountry("Australia", "AU"),
                new RangeDatasetCountry("New Zealand", "NZ")]);
        var service = CreateService(new FixtureHttpHandler(), new FakeIucnRedListClient(), store);

        var result = await service.GetSuggestionAsync(new WikipediaImportResult
        {
            ScientificName = "Panthera leo",
            TaxonomicClass = "mammal"
        }, false);

        Assert.Equal(9, result.Suggestion!.CountryCount);
        Assert.Equal(9, result.Suggestion.Countries.Count);
        Assert.Null(result.Suggestion.SuggestedRangeRegion);
        Assert.Equal(RangeKindCatalog.FoundIn, result.Suggestion.SuggestedRangeKind);
        Assert.Contains("worldwide", result.Suggestion.Areas);
        Assert.InRange(result.Suggestion.Areas.Count, 1, RangeAreaCatalog.MaxPerAnimal);
    }

    [Fact]
    public async Task Worms_removes_only_alien_countries_without_native_or_unspecified_records()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("worms-name/Test_fish",
            """[{"status":"accepted","valid_AphiaID":9876}]""");
        handler.Override("worms-distributions/9876", """
        [
            {"locality":"The Bahamas","higherGeography":"Caribbean Sea","establishmentMeans":"Alien"},
            {"locality":"Cuba","higherGeography":"Caribbean Sea","establishmentMeans":"Alien"},
            {"locality":"Canada","higherGeography":"North Atlantic","establishmentMeans":"Native"}
        ]
        """);
        var iucn = new FakeIucnRedListClient();
        var store = new FakeRangeDatasetStore();
        store.Matches["sealifebase_range"] = new RangeDatasetMatch("sealifebase_range", "SeaLifeBase",
            "https://sealifebase.example/taxa", "CC BY-NC 4.0", "https://creativecommons.org/licenses/by-nc/4.0/",
            "SeaLifeBase citation", true,
            [new RangeDatasetCountry("Bahamas", "BS"), new RangeDatasetCountry("Cuba", "CU"),
                new RangeDatasetCountry("Canada", "CA")]);
        var service = CreateService(handler, iucn, store);

        var result = await service.GetSuggestionAsync(new WikipediaImportResult
        {
            ScientificName = "Test fish",
            TaxonomicClass = "bird"
        }, false);

        Assert.Equal(["Canada"], result.Suggestion!.Countries);
        Assert.Contains(result.Suggestion.Warnings,
            warning => warning.Contains("Bahamas") && warning.Contains("Cuba"));
        Assert.Equal(["iucn", "sealifebase_range", "worms"],
            result.SourcesTried.Select(source => source.Source));
        Assert.Equal("found", result.SourcesTried[1].Outcome);
        Assert.Equal("found", result.SourcesTried[2].Outcome);
        var wormsAttribution = Assert.Single(result.Suggestion.Attribution!.SupplementalSources);
        Assert.Equal("CC BY 4.0", wormsAttribution.LicenceName);
        Assert.Contains("10.14284/170", wormsAttribution.Citation);
        Assert.DoesNotContain("gbif", result.SourcesTried.Select(source => source.Source));
        Assert.Empty(handler.MissingKeys);
    }

    [Fact]
    public async Task Gbif_checklist_distributions_are_filtered_and_normalized_before_fallback_completes()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("gbif-match/Test_species",
            """{"matchType":"EXACT","status":"ACCEPTED","usageKey":1234}""");
        handler.Override("gbif-distributions/1234", """
        {"results":[
            {"status":"PRESENT","establishmentMeans":"NATIVE","locality":"Australia","locationId":"AU"},
            {"status":"PRESENT","establishmentMeans":"NATIVE","locality":"Cote d'Ivoire"},
            {"status":"PRESENT","establishmentMeans":"INTRODUCED","locality":"New Zealand","locationId":"NZ"},
            {"status":"PRESENT","establishmentMeans":"NATIVE","locality":"Africa"},
            {"status":"ABSENT","establishmentMeans":"NATIVE","locality":"Canada","locationId":"CA"}
        ]}
        """);
        var iucn = new FakeIucnRedListClient();
        var store = new FakeRangeDatasetStore();
        var service = CreateService(handler, iucn, store);

        var result = await service.GetSuggestionAsync(new WikipediaImportResult
        {
            ScientificName = "Test species",
            TaxonomicClass = "reptile"
        }, false);

        Assert.Equal(["Australia", "Côte d'Ivoire"], result.Suggestion!.Countries);
        Assert.Contains("australia", result.Suggestion.Areas);
        Assert.DoesNotContain("oceania", result.Suggestion.Areas);
        Assert.Contains("africa", result.Suggestion.Areas);
        Assert.Contains(result.Suggestion.Warnings,
            warning => warning.Contains("GBIF records come from observations"));
        Assert.Equal("https://www.gbif.org/species/1234", result.Suggestion.SourceUrl);
        Assert.Equal(["iucn", "sealifebase_range", "gbif"],
            result.SourcesTried.Select(source => source.Source));
        Assert.Empty(handler.MissingKeys);
    }

    [Theory]
    [InlineData("Australia", "AU", "australia")]
    [InlineData("Norfolk Island", "NF", "australia")]
    [InlineData("Christmas Island", "CX", "australia")]
    [InlineData("Cocos (Keeling) Islands", "CC", "australia")]
    [InlineData("New Zealand", "NZ", "new zealand")]
    [InlineData("Papua New Guinea", "PG", "new guinea")]
    [InlineData("Fiji", "FJ", "pacific islands")]
    public async Task Dataset_suggestions_use_finer_Oceania_areas(string name, string code, string expectedArea)
    {
        var suggestion = await SuggestFromCountries((name, code));

        Assert.Equal([expectedArea], suggestion.Areas);
        Assert.DoesNotContain("oceania", suggestion.Areas);
    }

    [Fact]
    public async Task Dataset_suggestions_split_Southeast_Asia_and_keep_both_Asia_values_when_needed()
    {
        var southeastAsia = await SuggestFromCountries(("Thailand", "TH"));
        var combined = await SuggestFromCountries(("India", "IN"), ("Indonesia", "ID"));

        Assert.Equal(["southeast asia"], southeastAsia.Areas);
        Assert.Equal(["asia", "southeast asia"], combined.Areas);
    }

    [Fact]
    public async Task Finer_regions_still_count_as_one_continent_for_the_worldwide_rule()
    {
        var threeContinents = await SuggestFromCountries(
            ("Australia", "AU"), ("New Zealand", "NZ"), ("Papua New Guinea", "PG"), ("Fiji", "FJ"),
            ("India", "IN"), ("Indonesia", "ID"), ("Nigeria", "NG"));
        var fourContinents = await SuggestFromCountries(
            ("Australia", "AU"), ("New Zealand", "NZ"), ("Papua New Guinea", "PG"), ("Fiji", "FJ"),
            ("India", "IN"), ("Indonesia", "ID"), ("Nigeria", "NG"), ("France", "FR"));

        Assert.DoesNotContain("worldwide", threeContinents.Areas);
        Assert.Contains("worldwide", fourContinents.Areas);
    }

    [Fact]
    public async Task Gbif_occurrence_fallback_applies_record_count_share_and_introduced_record_filters()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("gbif-match/Occurrence_test",
            """{"matchType":"EXACT","status":"SYNONYM","usageKey":43,"acceptedUsageKey":44}""");
        handler.Override("gbif-distributions/44", """{"results":[]}""");
        handler.Override("gbif-occurrences/total", """
        {"facets":[{"counts":[
            {"name":"US","count":100},
            {"name":"NZ","count":50},
            {"name":"CA","count":4},
            {"name":"FR","count":20},
            {"name":"ES","count":10},
            {"name":"JP","count":2000}
        ]}]}
        """);
        handler.Override("gbif-occurrences/introduced", """
        {"facets":[{"counts":[
            {"name":"US","count":49},
            {"name":"NZ","count":24},
            {"name":"JP","count":1100}
        ]}]}
        """);
        var settings = new RangeSettings { GbifMinRecordsPerCountry = 5, GbifMinShare = 0.005 };
        var service = CreateService(handler, new FakeIucnRedListClient(), new FakeRangeDatasetStore(), settings);

        var result = await service.GetSuggestionAsync(new WikipediaImportResult
        {
            ScientificName = "Occurrence test",
            TaxonomicClass = "reptile"
        }, false);

        Assert.Equal(["France", "New Zealand", "United States"], result.Suggestion!.Countries);
        Assert.Equal("GBIF occurrences, wild records, min 5 per country", result.Suggestion.Detail);
        Assert.Contains(result.SourcesTried, source => source.Source == "gbif" && source.Outcome == "found");
        Assert.Contains(handler.RequestedUris, uri => uri.AbsolutePath == "/v1/species/44/distributions");
        var totalQuery = handler.RequestedUris.Single(uri => uri.AbsolutePath == "/v1/occurrence/search" &&
                                                              !uri.Query.Contains("establishmentMeans=", StringComparison.Ordinal));
        Assert.Contains("facet=country", totalQuery.Query, StringComparison.Ordinal);
        Assert.Contains("facetLimit=300", totalQuery.Query, StringComparison.Ordinal);
        Assert.Contains("hasCoordinate=true", totalQuery.Query, StringComparison.Ordinal);
        Assert.Contains("hasGeospatialIssue=false", totalQuery.Query, StringComparison.Ordinal);
        Assert.Contains("basisOfRecord=HUMAN_OBSERVATION", totalQuery.Query, StringComparison.Ordinal);
        Assert.Contains("basisOfRecord=PRESERVED_SPECIMEN", totalQuery.Query, StringComparison.Ordinal);
        Assert.Contains("basisOfRecord=MATERIAL_SAMPLE", totalQuery.Query, StringComparison.Ordinal);
        Assert.Contains("basisOfRecord=OCCURRENCE", totalQuery.Query, StringComparison.Ordinal);
        Assert.Equal(1, handler.RequestedKeys.Count(key => key == "gbif-occurrences/total"));
        Assert.Equal(1, handler.RequestedKeys.Count(key => key == "gbif-occurrences/introduced"));
        Assert.Empty(handler.MissingKeys);
    }

    private static RangeSuggestionService CreateService(FixtureHttpHandler handler, FakeIucnRedListClient iucn,
        FakeRangeDatasetStore store, RangeSettings? settings = null)
    {
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var rangeSettings = Options.Create(settings ?? new RangeSettings());
        var gbifClient = new GbifClient(new HttpClient(handler, false)
        {
            BaseAddress = new Uri("https://api.gbif.org/")
        }, memoryCache, rangeSettings);
        var wormsClient = new WormsClient(new HttpClient(handler, false)
        {
            BaseAddress = new Uri("https://www.marinespecies.org/rest/")
        }, memoryCache, rangeSettings);
        return new RangeSuggestionService(memoryCache, store, gbifClient, iucn, wormsClient, rangeSettings,
            NullLogger<RangeSuggestionService>.Instance);
    }

    private static async Task<RangeSuggestion> SuggestFromCountries(params (string Name, string Code)[] countries)
    {
        var store = new FakeRangeDatasetStore();
        store.Matches["mdd"] = new RangeDatasetMatch("mdd", "MDD", "https://mdd.example/species",
            "CC BY 4.0", "https://creativecommons.org/licenses/by/4.0/", "MDD citation", false,
            countries.Select(country => new RangeDatasetCountry(country.Name, country.Code)).ToArray());
        var service = CreateService(new FixtureHttpHandler(), new FakeIucnRedListClient(), store);
        var result = await service.GetSuggestionAsync(new WikipediaImportResult
        {
            ScientificName = "Panthera leo",
            TaxonomicClass = "mammal"
        }, false);
        return result.Suggestion!;
    }
}