using AnimalDatabase.Api.Controllers;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using Microsoft.AspNetCore.Mvc;
using AnimalDatabase.Api.Services;
using System.Net;
using System.Text.Json;

namespace AnimalDatabase.Api.Tests;

public class WikipediaControllerTests
{
    private static (WikipediaController Controller, FixtureHttpHandler Handler) Create(
        TestIucnStatusService? iucnStatusService = null,
        TestIucnLogger<WikipediaController>? logger = null, FakeTraitDatasetStore? traitDatasetStore = null,
        FakeRangeSuggestionService? rangeSuggestionService = null)
    {
        var (importer, handler) = TestImporter.Create();
        var eol = new EolClient(new HttpClient(handler));

        return (new WikipediaController(importer, traitDatasetStore ?? new FakeTraitDatasetStore(), eol,
            iucnStatusService ?? new TestIucnStatusService(), rangeSuggestionService ?? new FakeRangeSuggestionService(),
            logger ?? new TestIucnLogger<WikipediaController>()),
            handler);
    }

    [Fact]
    public async Task Import_includes_range_suggestion_without_replacing_the_imported_range()
    {
        var suggestion = new RangeSuggestion
        {
            SourceKind = "dataset",
            DatasetKey = "mdd",
            Label = "MDD",
            Countries = ["Kenya", "Tanzania"],
            CountryCount = 2,
            Areas = ["africa"],
            SuggestedRangeKind = "endemicTo",
            SuggestedRangeRegion = "Kenya and Tanzania"
        };
        var rangeService = new FakeRangeSuggestionService
        {
            Result = new RangeSuggestionResult(suggestion,
                [new RangeSourceTried { Source = "mdd", Outcome = "found" }])
        };
        var (controller, _) = Create(rangeSuggestionService: rangeService);

        var response = await controller.Import("okapi");

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Same(suggestion, result.RangeSuggestion);
        Assert.Equal(rangeService.LastImport!.RangeRegion, result.RangeRegion);
        Assert.Equal("mdd", Assert.Single(result.RangeSourcesTried).Source);
        Assert.Equal(1, rangeService.Calls);
    }

    [Fact]
    public async Task Range_suggestion_failure_does_not_fail_or_change_the_wikipedia_import()
    {
        var rangeService = new FakeRangeSuggestionService
        {
            Failure = new InvalidOperationException("Fixture failure")
        };
        var (controller, _) = Create(rangeSuggestionService: rangeService);

        var response = await controller.Import("okapi");

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Null(result.RangeSuggestion);
        Assert.Empty(result.RangeSourcesTried);
        Assert.Equal(rangeService.LastImport!.RangeRegion, result.RangeRegion);
        Assert.Equal(1, rangeService.Calls);
    }

    [Fact]
    public async Task Plain_name_returns_ok()
    {
        var (controller, handler) = Create();

        var response = await controller.Import("okapi");

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Equal("Okapi", result.CommonName);
        Assert.Contains("search/okapi", handler.RequestedKeys);
    }

    [Fact]
    public async Task Import_response_includes_dataset_source_and_licence_metadata()
    {
        var store = new FakeTraitDatasetStore
        {
            Matches =
            [
                new TraitDatasetMatch
                {
                    DatasetKey = "combine",
                    Label = "COMBINE",
                    SourceUrl = "https://example.test/combine",
                    LicenceName = "CC BY 4.0",
                    LicenceUrl = "https://example.test/licence",
                    Citation = "Example citation",
                    NonCommercialOnly = false,
                    LengthMm = 1417.22m,
                    LengthKind = "head_body"
                }
            ]
        };
        var (controller, _) = Create(traitDatasetStore: store);

        var response = await controller.Import("okapi");

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        var json = JsonSerializer.SerializeToElement(result, JsonSerializerOptions.Web);
        var source = json.GetProperty("factSources").EnumerateArray()
            .Single(item => item.GetProperty("fact").GetString() == "length");
        Assert.Equal("dataset", source.GetProperty("sourceKind").GetString());
        Assert.Equal("combine", source.GetProperty("datasetKey").GetString());
        Assert.Equal("head_body", source.GetProperty("detail").GetString());
        Assert.Equal("CC BY 4.0", source.GetProperty("licenceName").GetString());
        Assert.Equal("https://example.test/licence", source.GetProperty("licenceUrl").GetString());
        Assert.Equal("Example citation", source.GetProperty("citation").GetString());
        Assert.False(source.GetProperty("nonCommercialOnly").GetBoolean());
        Assert.Single(store.LookedUpNames);
    }

    [Fact]
    public async Task Import_response_includes_camel_case_license_fields()
    {
        var (controller, handler) = Create();
        var initialResponse = await controller.Import("okapi");
        var initialOk = Assert.IsType<OkObjectResult>(initialResponse.Result);
        var initialResult = Assert.IsType<WikipediaImportResult>(initialOk.Value);
        var fileName = WikipediaImporter.FileNameFromUrl(initialResult.ImageUrl!)!;
        handler.Override("imageinfo/Okapi", $$"""
        {
          "query": {
            "pages": [{
              "title": "File:{{fileName}}",
              "imageinfo": [{
                "descriptionurl": "http://commons.wikimedia.org/wiki/File:Okapi.jpg?utm_source=fixture",
                "extmetadata": {
                  "Artist": { "value": "Photographer / CC BY-SA 4.0" },
                  "LicenseShortName": { "value": "CC BY-SA 4.0" },
                  "LicenseUrl": { "value": "http://creativecommons.org/licenses/by-sa/4.0/" }
                }
              }]
            }]
          }
        }
        """);

        var response = await controller.Import("okapi");

        Assert.Contains("imageinfo/Okapi", handler.RequestedKeys);
        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        var json = JsonSerializer.SerializeToElement(result, JsonSerializerOptions.Web);
        Assert.Equal("Photographer", json.GetProperty("attribution").GetString());
        Assert.Equal("https://commons.wikimedia.org/wiki/File:Okapi.jpg", json.GetProperty("sourcePageUrl").GetString());
        Assert.Equal("CC BY-SA 4.0", json.GetProperty("licenseName").GetString());
        Assert.Equal("https://creativecommons.org/licenses/by-sa/4.0/", json.GetProperty("licenseUrl").GetString());
        Assert.Empty(handler.MissingKeys);
    }

    [Fact]
    public async Task Wikipedia_link_returns_ok_without_searching()
    {
        var (controller, handler) = Create();

        var response = await controller.Import("https://en.wikipedia.org/wiki/Aye-aye");

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Equal("Aye-aye", result.CommonName);
        Assert.Equal<decimal?>(2500m, result.WeightGramsMin);
        Assert.DoesNotContain(handler.RequestedKeys, k => k.StartsWith("search/"));
    }

    [Fact]
    public async Task Unknown_name_returns_not_found()
    {
        var (controller, _) = Create();

        var response = await controller.Import("qwxzvbnmplkjhgf animal");

        Assert.IsType<NotFoundObjectResult>(response.Result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://en.wikipedia.org/w/index.php?title=Okapi")]
    public async Task Empty_query_or_non_article_link_returns_bad_request(string query)
    {
        var (controller, handler) = Create();

        var response = await controller.Import(query);

        Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.Empty(handler.RequestedKeys);
    }

    [Fact]
    public async Task Too_long_query_returns_bad_request()
    {
        var (controller, handler) = Create();

        var response = await controller.Import(new string('a', 301));

        Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.Empty(handler.RequestedKeys);
    }

    [Fact]
    public async Task Unreachable_wikipedia_returns_bad_gateway()
    {
        var (controller, handler) = Create();
        handler.Failure = new HttpRequestException("offline");

        var response = await controller.Import("okapi");

        var result = Assert.IsType<ObjectResult>(response.Result);
        Assert.Equal(502, result.StatusCode);
    }

    [Fact]
    public async Task Slow_wikipedia_returns_gateway_timeout()
    {
        var (controller, handler) = Create();
        handler.Failure = new TaskCanceledException("timeout");

        var response = await controller.Import("okapi");

        var result = Assert.IsType<ObjectResult>(response.Result);
        Assert.Equal(504, result.StatusCode);
    }

    [Fact]
    public async Task Okapi_keeps_wikipedia_lifespan_over_anage()
    {
        var (controller, handler) = Create();
        
        var response = await controller.Import("okapi");

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Equal(360m, result.LifespanMonthsMax);
    }

    [Fact]
    public async Task Import_still_works_when_eol_is_down()
    {
        var (controller, handler) = Create();
        handler.FailNext("eol-search/Okapia_johnstoni", HttpStatusCode.InternalServerError);
        var response = await controller.Import("okapi");
        
        Assert.IsType<OkObjectResult>(response.Result);
    }

    [Fact]
    public async Task Import_still_uses_wikipedia_when_trusted_dataset_lookup_fails()
    {
        var store = new FakeTraitDatasetStore { FindFailure = new InvalidOperationException("private db detail") };
        var logger = new TestIucnLogger<WikipediaController>();
        var (controller, _) = Create(logger: logger, traitDatasetStore: store);

        var response = await controller.Import("okapi");

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Equal(360m, result.LifespanMonthsMax);
        Assert.Single(store.LookedUpNames);
        Assert.Contains("InvalidOperationException", string.Join(" ", logger.Messages));
        Assert.DoesNotContain("private db detail", string.Join(" ", logger.Messages));
    }

    [Fact]
    public async Task Import_uses_iucn_fields_when_enrichment_succeeds()
    {
        var iucn = new TestIucnStatusService
        {
            TokenConfigured = true,
            Enrich = result =>
            {
                result.IucnTaxonId = 15951;
                result.IucnStatus = "endangered";
                result.IucnStatusSource = "iucn-red-list";
                result.IucnAssessmentYear = 2021;
            }
        };
        var (controller, _) = Create(iucn);

        var response = await controller.Import("okapi");

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Equal(15951, result.IucnTaxonId);
        Assert.Equal("endangered", result.IucnStatus);
        Assert.Equal("iucn-red-list", result.IucnStatusSource);
        Assert.Equal(2021, result.IucnAssessmentYear);
        Assert.Equal(1, iucn.EnrichCalls);
    }

    [Fact]
    public async Task Import_does_not_call_iucn_enrichment_when_the_token_is_missing()
    {
        var iucn = new TestIucnStatusService
        {
            Enrich = _ => throw new InvalidOperationException("Enrichment should not run")
        };
        var (baselineController, _) = Create();
        var baselineResponse = await baselineController.Import("okapi");
        var baselineOk = Assert.IsType<OkObjectResult>(baselineResponse.Result);
        var baseline = Assert.IsType<WikipediaImportResult>(baselineOk.Value);
        var (controller, _) = Create(iucn);

        var response = await controller.Import("okapi");

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Equal(0, iucn.EnrichCalls);
        Assert.Equal(baseline.IucnStatus, result.IucnStatus);
        Assert.Equal(baseline.IucnTaxonId, result.IucnTaxonId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Import_keeps_fallback_fields_when_iucn_enrichment_throws(bool timeout)
    {
        var (baselineController, _) = Create();
        var baselineResponse = await baselineController.Import("okapi");
        var baselineOk = Assert.IsType<OkObjectResult>(baselineResponse.Result);
        var baseline = Assert.IsType<WikipediaImportResult>(baselineOk.Value);
        var iucn = new TestIucnStatusService
        {
            TokenConfigured = true,
            Enrich = result =>
            {
                result.IucnStatus = "endangered";
                result.IucnStatusSource = "iucn-red-list";
                throw timeout
                    ? new TaskCanceledException("timeout")
                    : new HttpRequestException("test-iucn-token-not-real");
            }
        };
        var logger = new TestIucnLogger<WikipediaController>();
        var (controller, _) = Create(iucn, logger);

        var response = await controller.Import("okapi");

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Equal(baseline.IucnStatus, result.IucnStatus);
        Assert.Equal(baseline.IucnTaxonId, result.IucnTaxonId);
        Assert.Equal(baseline.IucnStatusSource, result.IucnStatusSource);
        Assert.Equal(baseline.IucnAssessmentYear, result.IucnAssessmentYear);
        Assert.Contains(logger.Messages, message => message.Contains("retaining the imported status"));
        Assert.DoesNotContain("test-iucn-token-not-real", string.Join(" ", logger.Messages));
    }
    
    [Fact]
    public async Task Shoebill_gets_lifespan_from_eol_when_no_trusted_dataset_has_one()
    {
        var (importer, handler) = TestImporter.Create();
        handler.Override("eol-search/Balaeniceps_rex", """{"results":[{"id":3}]}""");
        handler.Override("eol-page/3", """{"taxonConcept":{"dataObjects":[{"description":"<strong>Range lifespan<br><span>Status: captivity</span>:</strong> 22 to 31 years.<strong>Range lifespan<br><span>Status: wild</span>:</strong> 8 (high) years."}]}}""");

        var eol = new EolClient(new HttpClient(handler));
        var controller = new WikipediaController(importer, new FakeTraitDatasetStore(), eol, new TestIucnStatusService(),
            new FakeRangeSuggestionService(), new TestIucnLogger<WikipediaController>());

        var response = await controller.Import("shoebill");

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Equal(96m, result.LifespanMonthsMax);
        Assert.Equal("eol", Assert.Single(result.FactSources, source => source.Fact == "lifespan").SourceKind);
    }

    [Theory]
    [InlineData("Rafflesia arnoldii")]
    [InlineData("Amanita muscaria")]
    public async Task Non_animal_kingdoms_return_422_without_enrichment(string title)
    {
        var iucn = new TestIucnStatusService { TokenConfigured = true };
        var (controller, handler) = Create(iucn);

        var response = await controller.Import(WikipediaUrl(title));

        var rejected = Assert.IsType<UnprocessableEntityObjectResult>(response.Result);
        Assert.Equal("That article isn't about an animal.", rejected.Value);
        Assert.Equal(0, iucn.EnrichCalls);
        Assert.DoesNotContain(handler.RequestedKeys, key => key.StartsWith("eol-", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Albert Einstein")]
    [InlineData("Vienna")]
    public async Task Non_taxon_items_with_zero_bindings_return_422(string title)
    {
        var (controller, _) = Create();

        var response = await controller.Import(WikipediaUrl(title));

        var rejected = Assert.IsType<UnprocessableEntityObjectResult>(response.Result);
        Assert.Equal("That article isn't about an animal.", rejected.Value);
    }

    [Theory]
    [InlineData("Euplectella aspergillum")]
    [InlineData("Dodo")]
    [InlineData("Bengal tiger")]
    public async Task Animalia_ancestors_are_accepted_without_warnings(string title)
    {
        var (controller, _) = Create();

        var response = await controller.Import(WikipediaUrl(title));

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Summary_without_a_wikibase_item_is_accepted_with_a_warning()
    {
        const string title = "Unknown taxon";
        var (controller, _) = Create();

        var response = await controller.Import(WikipediaUrl(title));

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Contains("Couldn't check on Wikidata whether this is an animal.", result.Warnings);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_taxon_queries_are_accepted_with_an_animal_check_warning(bool throwException)
    {
        const string title = "Sparql unavailable example";
        const string qid = "Q1234567";
        var (controller, handler) = Create();
        handler.Override(SummaryKey(title), Summary(title, qid));
        if (throwException)
        {
            handler.ThrowNext($"sparql/{qid}", new HttpRequestException("fixture failure"));
        }
        else
        {
            handler.FailNext($"sparql/{qid}", HttpStatusCode.InternalServerError);
            handler.FailNext($"sparql/{qid}", HttpStatusCode.InternalServerError);
        }

        var response = await controller.Import(WikipediaUrl(title));

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Contains("Couldn't check on Wikidata whether this is an animal.", result.Warnings);
    }

    [Fact]
    public async Task Nonempty_ancestor_chain_without_a_kingdom_is_accepted_with_a_warning()
    {
        const string title = "Unclassified taxon";
        const string qid = "Q1234568";
        var (controller, handler) = Create();
        handler.Override(SummaryKey(title), Summary(title, qid));
        handler.Override($"sparql/{qid}", SparqlResponse(("Eukaryota", "Q19858692")));

        var response = await controller.Import(WikipediaUrl(title));

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Contains("Couldn't confirm on Wikidata that this is an animal.", result.Warnings);
    }

    [Fact]
    public async Task Failed_claims_do_not_fail_import_or_fill_claim_fields()
    {
        const string title = "Claims unavailable example";
        const string qid = "Q1234569";
        var (controller, handler) = Create();
        handler.Override(SummaryKey(title), Summary(title, qid));
        handler.Override($"sparql/{qid}", SparqlResponse(("Animalia", "Q36732")));
        handler.FailNext($"claims/{qid}", HttpStatusCode.InternalServerError);
        handler.FailNext($"claims/{qid}", HttpStatusCode.InternalServerError);

        var response = await controller.Import(WikipediaUrl(title));

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Null(result.ScientificName);
        Assert.Null(result.IucnStatus);
        Assert.Null(result.LengthMmMin);
        Assert.Empty(result.Warnings);
    }

    private static string SummaryKey(string title) => "summary/" + title.Replace(' ', '_');

    private static string WikipediaUrl(string title) =>
        "https://en.wikipedia.org/wiki/" + Uri.EscapeDataString(title.Replace(' ', '_'));

    private static string Summary(string title, string? qid)
    {
        var summary = new Dictionary<string, object?>
        {
            ["type"] = "standard",
            ["title"] = title,
            ["extract"] = $"{title} is a taxon."
        };
        if (qid is not null)
        {
            summary["wikibase_item"] = qid;
        }

        return JsonSerializer.Serialize(summary);
    }

    private static string SparqlResponse(params (string Name, string? Rank)[] taxa)
    {
        var bindings = taxa.Select(taxon =>
        {
            var binding = new Dictionary<string, object>
            {
                ["name"] = new { type = "literal", value = taxon.Name }
            };
            if (taxon.Rank is not null)
            {
                binding["rank"] = new
                {
                    type = "uri",
                    value = $"http://www.wikidata.org/entity/{taxon.Rank}"
                };
            }

            return binding;
        }).ToArray();
        return JsonSerializer.Serialize(new { head = new { vars = new[] { "rank", "name" } }, results = new { bindings } });
    }
}
