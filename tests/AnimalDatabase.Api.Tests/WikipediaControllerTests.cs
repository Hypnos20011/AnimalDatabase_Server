using AnimalDatabase.Api.Controllers;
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
        TestIucnLogger<WikipediaController>? logger = null)
    {
        var (importer, handler) = TestImporter.Create();
        var anAge = new AnAgeSource(Path.Combine(AppContext.BaseDirectory, "Data", "Reference", "anage_data.txt")); 
        var sealife = new SeaLifeBaseSource( 
            Path.Combine(AppContext.BaseDirectory, "Data", "Reference", "sealifebase_data.txt"), 
            Path.Combine(AppContext.BaseDirectory, "Data", "Reference", "fishbase_data.txt")); 
        var eol = new EolClient(new HttpClient(handler));

        return (new WikipediaController(importer, anAge, sealife, eol,
            iucnStatusService ?? new TestIucnStatusService(), logger ?? new TestIucnLogger<WikipediaController>()),
            handler);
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
    public async Task Shoebill_gets_lifespan_from_eol_when_anage_has_none()
    {
        var realAnAge = Path.Combine(AppContext.BaseDirectory, "Data", "Reference", "anage_data.txt");
        var emptyAnAge = Path.GetTempFileName();
        File.WriteAllLines(emptyAnAge, File.ReadLines(realAnAge).Take(1));

        var (importer, handler) = TestImporter.Create();
        handler.Override("eol-search/Balaeniceps_rex", """{"results":[{"id":3}]}""");
        handler.Override("eol-page/3", """{"taxonConcept":{"dataObjects":[{"description":"<strong>Range lifespan<br><span>Status: captivity</span>:</strong> 22 to 31 years.<strong>Range lifespan<br><span>Status: wild</span>:</strong> 8 (high) years."}]}}""");

        var anAge = new AnAgeSource(emptyAnAge);
        var sealife = new SeaLifeBaseSource( 
            Path.Combine(AppContext.BaseDirectory, "Data", "Reference", "sealifebase_data.txt"), 
            Path.Combine(AppContext.BaseDirectory, "Data", "Reference", "fishbase_data.txt"));
        var eol = new EolClient(new HttpClient(handler));
        var controller = new WikipediaController(importer, anAge, sealife, eol, new TestIucnStatusService(),
            new TestIucnLogger<WikipediaController>());

        var response = await controller.Import("shoebill");

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var result = Assert.IsType<WikipediaImportResult>(ok.Value);
        Assert.Equal(96m, result.LifespanMonthsMax);
    }
}
