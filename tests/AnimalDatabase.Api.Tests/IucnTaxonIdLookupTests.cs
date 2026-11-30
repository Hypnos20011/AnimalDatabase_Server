using System.Net;
using System.Text.Json;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

public class IucnTaxonIdLookupTests
{
    [Fact]
    public async Task Scientific_name_match_emits_update_with_null_guard()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("sparql/p225/Hyalinobatrachium_fleischmanni", SparqlBinding("Q612124", "Q7432", "55014"));
        var lookup = new IucnTaxonIdLookup(new HttpClient(handler), TimeSpan.Zero);

        var result = await lookup.GenerateAsync([new IucnTaxonIdInput(42, "Hyalinobatrachium fleischmanni", null)]);

        Assert.Equal(
            "UPDATE animals SET iucn_taxon_id = 55014 WHERE id = 42 AND iucn_taxon_id IS NULL;" + Environment.NewLine,
            result.Sql);
        Assert.Equal("updated", Assert.Single(result.Report).Status);
        Assert.Equal("query.wikidata.org", Assert.Single(handler.RequestedUris).Host);
    }

    [Fact]
    public async Task Missing_p627_emits_no_update()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("sparql/p225/Species_name", """{"results":{"bindings":[]}}""");
        handler.Override("search/species_name", """{"query":{"pages":[{"index":1,"title":"Species name"}]}}""");
        handler.Override("summary/Species_name", """{"wikibase_item":"Q100"}""");
        handler.Override("claims/Q100", """{"entities":{"Q100":{"claims":{}}}}""");
        var lookup = new IucnTaxonIdLookup(new HttpClient(handler), TimeSpan.Zero);

        var result = await lookup.GenerateAsync([new IucnTaxonIdInput(7, "Species name", "Common name")]);

        Assert.Empty(result.Sql);
        Assert.Equal("missing-p627", Assert.Single(result.Report).Status);
        Assert.Contains("claims/Q100", handler.RequestedKeys);
    }

    [Fact]
    public async Task Check_urls_omits_a_404_taxon_and_reports_it_as_skipped()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("sparql/p225/Hyalinobatrachium_fleischmanni", SparqlBinding("Q612124", "Q7432", "55014"));
        handler.FailNext("iucn/55014", HttpStatusCode.NotFound);
        var lookup = new IucnTaxonIdLookup(new HttpClient(handler), TimeSpan.Zero);

        var result = await lookup.GenerateAsync(
            [new IucnTaxonIdInput(42, "Hyalinobatrachium fleischmanni", null)], checkUrls: true);

        Assert.Empty(result.Sql);
        Assert.Equal("skipped-iucn-404", Assert.Single(result.Report).Status);
        Assert.Contains("iucn/55014", handler.RequestedKeys);
    }

    [Fact]
    public async Task Ambiguous_matches_prefer_species_and_are_listed_in_report()
    {
        var handler = new FixtureHttpHandler();
        handler.Override("sparql/p225/Test_species", """{"results":{"bindings":[{"item":{"value":"http://www.wikidata.org/entity/Q100"},"rank":{"value":"http://www.wikidata.org/entity/Q34740"},"taxonId":{"value":"1000"}},{"item":{"value":"http://www.wikidata.org/entity/Q200"},"rank":{"value":"http://www.wikidata.org/entity/Q7432"},"taxonId":{"value":"2000"}}]}}""");
        var lookup = new IucnTaxonIdLookup(new HttpClient(handler), TimeSpan.Zero);

        var result = await lookup.GenerateAsync([new IucnTaxonIdInput(10, "Test species", null)]);

        Assert.Contains("iucn_taxon_id = 2000", result.Sql);
        Assert.Equal(["Q100", "Q200"], Assert.Single(result.Report).AmbiguousWikidataItems);
    }

    private static string SparqlBinding(string itemId, string rank, string taxonId) =>
        JsonSerializer.Serialize(new
        {
            results = new
            {
                bindings = new[]
                {
                    new
                    {
                        item = new { value = $"http://www.wikidata.org/entity/{itemId}" },
                        rank = new { value = $"http://www.wikidata.org/entity/{rank}" },
                        taxonId = new { value = taxonId }
                    }
                }
            }
        });
}