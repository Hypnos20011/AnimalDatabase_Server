using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AnimalDatabase.Api.Tests;

public class AnimalWorkflowEndpointTests
{
    [Fact]
    public async Task Animal_list_keeps_existing_fields_and_exposes_only_public_iucn_metadata()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(17, AnimalStatus.Approved);
        var sourceAnimal = repository.Animals[17];
        sourceAnimal.CommonName = "Lion";
        sourceAnimal.ScientificName = "Panthera leo";
        sourceAnimal.IucnStatus = "endangered";
        sourceAnimal.IucnTaxonId = 15951;
        sourceAnimal.IucnAssessmentId = 510003;
        sourceAnimal.IucnStatusSource = "iucn-red-list";
        sourceAnimal.IucnAssessmentYear = 2021;
        sourceAnimal.IucnRedListVersion = "2026-2";
        sourceAnimal.LengthMmMax = 1200m;
        sourceAnimal.RangeAreas = ["oceania", "asia"];
        repository.AllResult = [sourceAnimal];
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var response = await client.GetAsync("/api/animals");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var animal = Assert.Single(document.RootElement.EnumerateArray());

        foreach (var existingField in new[]
                 {
                     "id", "createdAt", "updatedAt", "commonName", "scientificName", "family", "taxonomicClass",
                     "lengthMmMin", "lengthMmMax", "wingspanMmMin", "wingspanMmMax",
                     "legSpanMmMin", "legSpanMmMax", "heightMmMin", "heightMmMax", "weightGramsMin",
                     "weightGramsMax", "lifespanMonthsMin", "lifespanMonthsMax", "iucnStatus", "iucnTaxonId",
                     "habitat", "habitatTypes", "rangeRegion", "rangeAreas", "unknownFacts", "dangerLevel",
                     "activityPattern", "skittishness", "handlingOk", "rangeKind", "isEndemic", "endemicTo",
                     "profile", "sourceUrl", "thumbnailUrl", "thumbnailFocusX", "thumbnailFocusY", "thumbnail",
                     "status", "submittedBy", "reviewedAt", "reviewNote"
                 })
        {
            Assert.True(animal.TryGetProperty(existingField, out _), $"Missing existing JSON field {existingField}.");
        }

        Assert.False(animal.TryGetProperty("rangeCountries", out _));
        Assert.Null(typeof(Animal).GetProperty("RangeCountries"));
        Assert.Null(typeof(CreateAnimalRequest).GetProperty("RangeCountries"));
        Assert.False(animal.TryGetProperty("rangeKindStorage", out _));
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("dangerLevel").ValueKind);
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("activityPattern").ValueKind);
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("skittishness").ValueKind);
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("handlingOk").ValueKind);
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("rangeKind").ValueKind);
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("isEndemic").ValueKind);
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("endemicTo").ValueKind);
        Assert.Equal("iucn-red-list", animal.GetProperty("iucnStatusSource").GetString());
        Assert.Equal(2021, animal.GetProperty("iucnAssessmentYear").GetInt32());
        Assert.Equal("2026-2", animal.GetProperty("iucnRedListVersion").GetString());
        Assert.Equal("https://www.iucnredlist.org/species/15951/510003",
            animal.GetProperty("iucnAssessmentUrl").GetString());
        Assert.False(animal.TryGetProperty("iucnAssessmentId", out _));
        Assert.False(animal.TryGetProperty("factSources", out _));
        Assert.Equal(["oceania", "asia"], animal.GetProperty("rangeAreas").EnumerateArray()
            .Select(area => area.GetString()));

        sourceAnimal.FactSources =
        [
            new AnimalFactSource
            {
                Fact = "length", SourceKind = "dataset", DatasetKey = "combine", Label = "COMBINE",
                LicenceName = "CC BY 4.0", LicenceUrl = "https://example.test/licence",
                Citation = "Example citation", NonCommercialOnly = true
            },
            new AnimalFactSource
            {
                Fact = "range", SourceKind = "dataset", DatasetKey = "mdd", Label = "MDD",
                SourceUrl = "https://example.test/mdd", Detail = "Native distribution",
                LicenceName = "CC BY 4.0", LicenceUrl = "https://creativecommons.org/licenses/by/4.0/",
                Citation = "MDD citation"
            }
        ];
        using var detailResponse = await client.GetAsync("/api/animals/17");
        using var detailDocument = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        Assert.False(detailDocument.RootElement.TryGetProperty("rangeCountries", out _));
        Assert.Equal(["oceania", "asia"], detailDocument.RootElement.GetProperty("rangeAreas").EnumerateArray()
            .Select(area => area.GetString()));
        var sources = detailDocument.RootElement.GetProperty("factSources").EnumerateArray().ToArray();
        Assert.Equal(2, sources.Length);
        var source = sources.Single(item => item.GetProperty("fact").GetString() == "length");
        Assert.Equal("length", source.GetProperty("fact").GetString());
        Assert.Equal("dataset", source.GetProperty("sourceKind").GetString());
        Assert.Equal("CC BY 4.0", source.GetProperty("licenceName").GetString());
        Assert.Equal("https://example.test/licence", source.GetProperty("licenceUrl").GetString());
        Assert.Equal("Example citation", source.GetProperty("citation").GetString());
        Assert.True(source.GetProperty("nonCommercialOnly").GetBoolean());

        var rangeSource = sources.Single(item => item.GetProperty("fact").GetString() == "range");
        Assert.Equal("dataset", rangeSource.GetProperty("sourceKind").GetString());
        Assert.Equal("mdd", rangeSource.GetProperty("datasetKey").GetString());
        Assert.Equal("MDD", rangeSource.GetProperty("label").GetString());
        Assert.Equal("https://example.test/mdd", rangeSource.GetProperty("sourceUrl").GetString());
        Assert.Equal("Native distribution", rangeSource.GetProperty("detail").GetString());
        Assert.Equal("CC BY 4.0", rangeSource.GetProperty("licenceName").GetString());

        sourceAnimal.FactSources =
        [
            new AnimalFactSource
            {
                Fact = "range", SourceKind = "iucn", Label = "IUCN Red List",
                SourceUrl = "https://example.test/iucn", Detail = "Native, Extant; 4 locations"
            }
        ];
        using var iucnResponse = await client.GetAsync("/api/animals/17");
        using var iucnDocument = JsonDocument.Parse(await iucnResponse.Content.ReadAsStringAsync());
        var iucnSource = Assert.Single(iucnDocument.RootElement.GetProperty("factSources").EnumerateArray());
        Assert.Equal("iucn", iucnSource.GetProperty("sourceKind").GetString());
        Assert.Equal("IUCN Red List", iucnSource.GetProperty("label").GetString());
        Assert.Equal("https://example.test/iucn", iucnSource.GetProperty("sourceUrl").GetString());
        Assert.Equal("Native, Extant; 4 locations", iucnSource.GetProperty("detail").GetString());
        Assert.Null(iucnSource.GetProperty("datasetKey").GetString());
        Assert.Null(iucnSource.GetProperty("licenceName").GetString());

        sourceAnimal.FactSources =
        [
            new AnimalFactSource
            {
                Fact = "range", SourceKind = "gbif", Label = "GBIF",
                SourceUrl = "https://www.gbif.org/species/42", Detail = "GBIF checklist distributions"
            }
        ];
        using var gbifResponse = await client.GetAsync("/api/animals/17");
        using var gbifDocument = JsonDocument.Parse(await gbifResponse.Content.ReadAsStringAsync());
        var gbifSource = Assert.Single(gbifDocument.RootElement.GetProperty("factSources").EnumerateArray());
        Assert.Equal("gbif", gbifSource.GetProperty("sourceKind").GetString());
        Assert.Equal("GBIF", gbifSource.GetProperty("label").GetString());
        Assert.Equal("https://www.gbif.org/species/42", gbifSource.GetProperty("sourceUrl").GetString());
        Assert.Equal("GBIF checklist distributions", gbifSource.GetProperty("detail").GetString());
        Assert.Null(gbifSource.GetProperty("datasetKey").GetString());
        Assert.Null(gbifSource.GetProperty("licenceName").GetString());
    }

    [Fact]
    public async Task Admin_create_rejects_trimmed_case_insensitive_scientific_name_duplicates_without_saving()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(20, AnimalStatus.Approved);
        repository.Animals[20].CommonName = "Lion";
        repository.Animals[20].ScientificName = "Panthera leo";
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            ValidAnimalRequest("Different common name", " PANTHERA LEO "));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("An animal with this scientific name already exists: Lion (id 20).",
            await ReadResponseString(response));
        Assert.Single(repository.Animals);
        Assert.Empty(repository.UpdatedIds);
    }

    [Fact]
    public async Task Admin_update_rejects_trimmed_case_insensitive_scientific_name_duplicates_without_saving()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(20, AnimalStatus.Approved);
        repository.Animals[20].CommonName = "Lion";
        repository.Animals[20].ScientificName = "Panthera leo";
        repository.AddAnimal(21, AnimalStatus.Approved);
        repository.Animals[21].CommonName = "Other cat";
        repository.Animals[21].ScientificName = "Panthera onca";
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Put, "/api/animals/21", ApiFactory.TestKey,
            ValidAnimalRequest("Other cat", " PANTHERA LEO "));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("An animal with this scientific name already exists: Lion (id 20).",
            await ReadResponseString(response));
        Assert.Equal("Panthera onca", repository.Animals[21].ScientificName);
        Assert.Empty(repository.UpdatedIds);
    }

    [Fact]
    public async Task Fact_sources_are_normalized_and_replaced_when_submitted()
    {
        var repository = new FakeAnimalRepository();
        var traitDatasetStore = new FakeTraitDatasetStore();
        traitDatasetStore.ExistingDatasetKeys.Add("combine");
        using var host = new TestHost(repository, traitDatasetStore: traitDatasetStore);
        var client = host.CreateClient();
        var sources = new[]
        {
            new AnimalFactSource
            {
                Fact = "Length",
                SourceKind = "Dataset",
                DatasetKey = " combine ",
                Label = "COMBINE",
                SourceUrl = "http://example.test/dataset",
                Detail = "head_body"
            }
        };

        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TesterKey,
            FactSourceAnimalRequest(sources, lengthMax: 1417.22m));
        using var created = await client.SendAsync(createRequest);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("length", repository.CreateRequests.Single().FactSources!.Single().Fact);
        Assert.Equal("dataset", repository.CreateRequests.Single().FactSources!.Single().SourceKind);
        Assert.Equal("combine", repository.CreateRequests.Single().FactSources!.Single().DatasetKey);

        var animalId = repository.Animals.Keys.Single();
        var replacement = new[]
        {
            new AnimalFactSource { Fact = "length", SourceKind = "manual", Label = "Field measurement" }
        };
        using var updateRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{animalId}", ApiFactory.TestKey,
            FactSourceAnimalRequest(replacement, lengthMax: 1417.22m));
        using var updated = await client.SendAsync(updateRequest);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("manual", Assert.Single(repository.Animals[animalId].FactSources!).SourceKind);
    }

    [Theory]
    [InlineData("wikipedia")]
    [InlineData("eol")]
    [InlineData("ai")]
    [InlineData("manual")]
    public async Task Accepts_each_non_dataset_fact_source_kind_without_a_dataset_key(string sourceKind)
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        var source = new AnimalFactSource
        {
            Fact = "length",
            SourceKind = sourceKind,
            SourceUrl = "http://example.test/source"
        };

        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TesterKey,
            FactSourceAnimalRequest([source], lengthMax: 100m));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(sourceKind, repository.CreateRequests.Single().FactSources!.Single().SourceKind);
    }

    [Theory]
    [InlineData("unknown-fact")]
    [InlineData("unknown-kind")]
    [InlineData("duplicate-fact")]
    [InlineData("missing-dataset")]
    [InlineData("unknown-dataset")]
    [InlineData("long-dataset")]
    [InlineData("extraneous-dataset")]
    [InlineData("long-label")]
    [InlineData("long-detail")]
    [InlineData("invalid-url")]
    [InlineData("malformed-url")]
    [InlineData("long-url")]
    [InlineData("empty-value")]
    [InlineData("invalid-range-kind")]
    [InlineData("invalid-range-dataset")]
    [InlineData("range-extraneous-dataset")]
    [InlineData("range-empty-value")]
    [InlineData("null-source")]
    public async Task Invalid_fact_sources_are_rejected_by_post_and_put(string scenario)
    {
        var repository = new FakeAnimalRepository();
        var traitDatasetStore = new FakeTraitDatasetStore();
        traitDatasetStore.ExistingDatasetKeys.Add("combine");
        using var host = new TestHost(repository, traitDatasetStore: traitDatasetStore);
        var client = host.CreateClient();
        var sources = InvalidFactSources(scenario);
        var lengthMax = scenario == "empty-value" ? (decimal?)null : 100m;
        var includeRange = scenario != "range-empty-value";

        using var postRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TesterKey,
            FactSourceAnimalRequest(sources, lengthMax: lengthMax, includeRangeValue: includeRange));
        using var postResponse = await client.SendAsync(postRequest);
        Assert.Equal(HttpStatusCode.BadRequest, postResponse.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(await ReadResponseString(postResponse)));

        using var putRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            FactSourceAnimalRequest(sources, lengthMax: lengthMax, includeRangeValue: includeRange));
        using var putResponse = await client.SendAsync(putRequest);
        Assert.Equal(HttpStatusCode.BadRequest, putResponse.StatusCode);
        Assert.Empty(repository.CreateRequests);
        Assert.Empty(repository.UpdateRequests);
    }

    [Theory]
    [InlineData("iucn")]
    [InlineData("gbif")]
    [InlineData("wikipedia")]
    [InlineData("manual")]
    [InlineData("dataset")]
    public async Task Valid_range_fact_source_kinds_are_accepted(string sourceKind)
    {
        var repository = new FakeAnimalRepository();
        var traitDatasetStore = new FakeTraitDatasetStore();
        traitDatasetStore.ExistingDatasetKeys.Add("mdd");
        using var host = new TestHost(repository, traitDatasetStore: traitDatasetStore);
        var client = host.CreateClient();
        var source = new AnimalFactSource
        {
            Fact = "range",
            SourceKind = sourceKind,
            DatasetKey = sourceKind == "dataset" ? "mdd" : null
        };

        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TesterKey,
            FactSourceAnimalRequest([source], lengthMax: null));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("range", repository.CreateRequests.Single().FactSources!.Single().Fact);
        Assert.Equal(sourceKind, repository.CreateRequests.Single().FactSources!.Single().SourceKind);
    }

    [Fact]
    public async Task Omitted_fact_sources_keep_unchanged_sources_and_remove_changed_or_empty_facts()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Approved);
        var animal = repository.Animals[1];
        animal.LengthMmMax = 100m;
        animal.FactSources = [new AnimalFactSource { Fact = "length", SourceKind = "manual" }];
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var unchangedRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            FactSourceAnimalRequest(null, lengthMax: 100m, includeFactSources: false));
        using var unchangedResponse = await client.SendAsync(unchangedRequest);
        Assert.Equal(HttpStatusCode.OK, unchangedResponse.StatusCode);
        Assert.Single(animal.FactSources!);

        using var changedRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            FactSourceAnimalRequest(null, lengthMax: 200m, includeFactSources: false));
        using var changedResponse = await client.SendAsync(changedRequest);
        Assert.Equal(HttpStatusCode.OK, changedResponse.StatusCode);
        Assert.Empty(animal.FactSources!);

        animal.FactSources = [new AnimalFactSource { Fact = "length", SourceKind = "manual" }];
        using var emptyRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            FactSourceAnimalRequest(null, lengthMax: null, includeFactSources: false));
        using var emptyResponse = await client.SendAsync(emptyRequest);
        Assert.Equal(HttpStatusCode.OK, emptyResponse.StatusCode);
        Assert.Empty(animal.FactSources!);
    }

    [Fact]
    public async Task Partial_fact_source_update_preserves_only_an_unchanged_range_source()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Approved);
        var animal = repository.Animals[1];
        animal.RangeRegion = "Africa";
        animal.RangeKind = RangeKindCatalog.FoundIn;
        animal.RangeAreas = ["africa"];
        animal.LengthMmMax = 100m;
        animal.FactSources =
        [
            new AnimalFactSource { Fact = "length", SourceKind = "manual" },
            new AnimalFactSource { Fact = "range", SourceKind = "dataset", DatasetKey = "mdd" }
        ];
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var unchangedRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            FactSourceAnimalRequest([new AnimalFactSource { Fact = "length", SourceKind = "manual" }], 100m,
                rangeRegion: " Africa ", rangeKind: RangeKindCatalog.FoundIn));
        using var unchangedResponse = await client.SendAsync(unchangedRequest);
        Assert.Equal(HttpStatusCode.OK, unchangedResponse.StatusCode);
        Assert.Contains(animal.FactSources!, source => source.Fact == "range" && source.DatasetKey == "mdd");

        using var changedRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            FactSourceAnimalRequest([new AnimalFactSource { Fact = "length", SourceKind = "manual" }], 100m,
                rangeRegion: "Asia", rangeKind: RangeKindCatalog.FoundIn, rangeAreas: ["asia"]));
        using var changedResponse = await client.SendAsync(changedRequest);
        Assert.Equal(HttpStatusCode.OK, changedResponse.StatusCode);
        Assert.DoesNotContain(animal.FactSources!, source => source.Fact == "range");
        Assert.Contains(animal.FactSources!, source => source.Fact == "length");
    }

    [Fact]
    public async Task Api_starts_and_serves_animal_list_without_legacy_reference_files()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var response = await client.GetAsync("/api/animals");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var referenceDirectory = Path.Combine(FindRepositoryRoot(), "Data", "Reference");
        Assert.False(File.Exists(Path.Combine(referenceDirectory, "anage_data.txt")));
        Assert.False(File.Exists(Path.Combine(referenceDirectory, "fishbase_data.txt")));
        Assert.False(File.Exists(Path.Combine(referenceDirectory, "sealifebase_data.txt")));
    }

    [Theory]
    [InlineData(AnimalStatus.Pending, "pending review")]
    [InlineData(AnimalStatus.Rejected, "rejected")]
    public async Task Admin_create_duplicate_message_includes_nonapproved_match_status(string status, string suffix)
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(612, status);
        repository.Animals[612].CommonName = "Existing animal";
        repository.Animals[612].ScientificName = "Panthera leo";
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            ValidAnimalRequest("New animal", "Panthera leo"));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal($"An animal with this scientific name already exists: Existing animal (id 612, {suffix}).",
            await ReadResponseString(response));
        Assert.Single(repository.Animals);
    }

    [Fact]
    public async Task Tester_create_can_name_a_visible_pending_duplicate()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(612, AnimalStatus.Pending, "tester");
        repository.Animals[612].CommonName = "Pending animal";
        repository.Animals[612].ScientificName = "Panthera leo";
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TesterKey,
            ValidAnimalRequest("New animal", "Panthera leo"));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("An animal with this scientific name already exists: Pending animal (id 612, pending review).",
            await ReadResponseString(response));
        Assert.Single(repository.Animals);
    }

    [Fact]
    public async Task Tester_create_does_not_reveal_a_rejected_duplicate()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(613, AnimalStatus.Rejected);
        repository.Animals[613].CommonName = "Hidden rejected animal";
        repository.Animals[613].ScientificName = "Panthera leo";
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TesterKey,
            ValidAnimalRequest("New animal", "Panthera leo"));

        using var response = await client.SendAsync(request);
        var message = await ReadResponseString(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("An animal with this scientific name already exists.", message);
        Assert.DoesNotContain("Hidden rejected animal", message);
        Assert.DoesNotContain("613", message);
        Assert.Single(repository.Animals);
    }

    [Theory]
    [InlineData("Panthera leo", "Panthera leonis")]
    [InlineData("Panthera leo", "Panthera  leo")]
    [InlineData("Café animal", "Cafe animal")]
    [InlineData("Panthera leo", "")]
    [InlineData("Panthera leo", null)]
    public async Task Create_allows_near_match_accent_difference_and_empty_scientific_names(
        string existingName, string? requestedName)
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(20, AnimalStatus.Approved);
        repository.Animals[20].CommonName = "Shared common name";
        repository.Animals[20].ScientificName = existingName;
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            ValidAnimalRequest("Shared common name", requestedName));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(2, repository.Animals.Count);
        Assert.Equal("Shared common name", repository.Animals[100].CommonName);
    }

    [Fact]
    public async Task Update_rejects_a_new_duplicate_without_changing_the_animal()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(20, AnimalStatus.Approved);
        repository.Animals[20].CommonName = "Lion";
        repository.Animals[20].ScientificName = "Panthera leo";
        repository.AddAnimal(21, AnimalStatus.Approved);
        repository.Animals[21].CommonName = "Tiger";
        repository.Animals[21].ScientificName = "Panthera tigris";
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Put, "/api/animals/20", ApiFactory.TestKey,
            ValidAnimalRequest("Changed lion", "Panthera tigris"));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("An animal with this scientific name already exists: Tiger (id 21).",
            await ReadResponseString(response));
        Assert.Equal("Lion", repository.Animals[20].CommonName);
        Assert.Equal("Panthera leo", repository.Animals[20].ScientificName);
        Assert.Empty(repository.UpdatedIds);
    }

    [Fact]
    public async Task Update_allows_its_unchanged_scientific_name_after_trimming()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(20, AnimalStatus.Approved);
        repository.Animals[20].CommonName = "Lion";
        repository.Animals[20].ScientificName = "Panthera leo";
        repository.AddAnimal(21, AnimalStatus.Pending);
        repository.Animals[21].ScientificName = "Panthera leo";
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Put, "/api/animals/20", ApiFactory.TestKey,
            ValidAnimalRequest("Updated lion", " PANTHERA LEO "));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Updated lion", repository.Animals[20].CommonName);
        Assert.Equal([20], repository.UpdatedIds);
    }

    [Fact]
    public async Task Admin_create_returns_normalized_endemic_range_and_game_facts()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(new
            {
                commonName = "Island bird",
                iucnStatus = IucnStatusCatalog.LeastConcern,
                habitatTypes = new[] { "forest" },
                rangeAreas = new[] { "africa" },
                rangeRegion = "  madagascar  ",
                rangeKind = RangeKindCatalog.EndemicTo,
                dangerLevel = "Mild",
                activityPattern = "Nocturnal",
                skittishness = "High",
                handlingOk = true
            }));

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var animal = document.RootElement;

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("Madagascar", animal.GetProperty("rangeRegion").GetString());
        Assert.Equal(RangeKindCatalog.EndemicTo, animal.GetProperty("rangeKind").GetString());
        Assert.True(animal.GetProperty("isEndemic").GetBoolean());
        Assert.Equal("Madagascar", animal.GetProperty("endemicTo").GetString());
        Assert.Equal("Mild", animal.GetProperty("dangerLevel").GetString());
        Assert.Equal("Nocturnal", animal.GetProperty("activityPattern").GetString());
        Assert.Equal("High", animal.GetProperty("skittishness").GetString());
        Assert.True(animal.GetProperty("handlingOk").GetBoolean());

        var id = animal.GetProperty("id").GetInt32();
        using var detailResponse = await client.GetAsync($"/api/animals/{id}");
        using var detailDocument = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        Assert.Equal(RangeKindCatalog.EndemicTo, detailDocument.RootElement.GetProperty("rangeKind").GetString());
        Assert.Equal("Madagascar", detailDocument.RootElement.GetProperty("endemicTo").GetString());
        Assert.Equal("Mild", detailDocument.RootElement.GetProperty("dangerLevel").GetString());
    }

    [Fact]
    public async Task Admin_create_defaults_to_found_in_and_ignores_legacy_endemic_fields()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(new
            {
                commonName = "Range animal",
                iucnStatus = IucnStatusCatalog.LeastConcern,
                habitatTypes = new[] { "forest" },
                rangeAreas = new[] { "africa" },
                rangeRegion = "Africa",
                isEndemic = true,
                endemicTo = "Client supplied value"
            }));

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var animal = document.RootElement;

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(RangeKindCatalog.FoundIn, animal.GetProperty("rangeKind").GetString());
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("dangerLevel").ValueKind);
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("activityPattern").ValueKind);
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("skittishness").ValueKind);
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("handlingOk").ValueKind);
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("isEndemic").ValueKind);
        Assert.Equal(JsonValueKind.Null, animal.GetProperty("endemicTo").ValueKind);
    }

    [Fact]
    public async Task Admin_update_preserves_an_omitted_range_kind_and_normalizes_the_new_place()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(18, AnimalStatus.Approved);
        repository.Animals[18].RangeKind = RangeKindCatalog.EndemicTo;
        repository.Animals[18].RangeRegion = "Lord Howe Island";
        repository.Animals[18].DangerLevel = "Mild";
        repository.Animals[18].ActivityPattern = "Diurnal";
        repository.Animals[18].Skittishness = "Low";
        repository.Animals[18].HandlingOk = false;
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Put, "/api/animals/18", ApiFactory.TestKey,
            JsonContent.Create(new
            {
                commonName = "Island bird",
                iucnStatus = IucnStatusCatalog.LeastConcern,
                habitatTypes = new[] { "forest" },
                rangeRegion = "  kingston   ISLAND "
            }));

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var animal = document.RootElement;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(RangeKindCatalog.EndemicTo, animal.GetProperty("rangeKind").GetString());
        Assert.Equal("Kingston ISLAND", animal.GetProperty("rangeRegion").GetString());
        Assert.True(animal.GetProperty("isEndemic").GetBoolean());
        Assert.Equal("Kingston ISLAND", animal.GetProperty("endemicTo").GetString());

        const string foundInRange = "Western coasts of Central and South America, including the Galápagos Islands";
        using var foundInRequest = CreateRequest(HttpMethod.Put, "/api/animals/18", ApiFactory.TestKey,
            JsonContent.Create(new
            {
                commonName = "Island bird",
                iucnStatus = IucnStatusCatalog.LeastConcern,
                habitatTypes = new[] { "forest" },
                rangeRegion = foundInRange,
                rangeKind = RangeKindCatalog.FoundIn
            }));
        using var foundInResponse = await client.SendAsync(foundInRequest);
        using var foundInDocument = JsonDocument.Parse(await foundInResponse.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, foundInResponse.StatusCode);
        Assert.Equal(foundInRange, foundInDocument.RootElement.GetProperty("rangeRegion").GetString());
        Assert.Equal(JsonValueKind.Null, foundInDocument.RootElement.GetProperty("isEndemic").ValueKind);
        Assert.Equal(JsonValueKind.Null, foundInDocument.RootElement.GetProperty("endemicTo").ValueKind);
        Assert.Equal(JsonValueKind.Null, foundInDocument.RootElement.GetProperty("dangerLevel").ValueKind);

        var longFoundInRange = new string('x', 200);
        using var longFoundInRequest = CreateRequest(HttpMethod.Put, "/api/animals/18", ApiFactory.TestKey,
            JsonContent.Create(new
            {
                commonName = "Island bird",
                iucnStatus = IucnStatusCatalog.LeastConcern,
                habitatTypes = new[] { "forest" },
                rangeRegion = longFoundInRange,
                rangeKind = RangeKindCatalog.FoundIn
            }));
        using var longFoundInResponse = await client.SendAsync(longFoundInRequest);
        using var longFoundInDocument = JsonDocument.Parse(await longFoundInResponse.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, longFoundInResponse.StatusCode);
        Assert.Equal(longFoundInRange, longFoundInDocument.RootElement.GetProperty("rangeRegion").GetString());
    }

    [Fact]
    public async Task Tester_create_and_update_ignore_game_values_while_range_kind_remains_editable()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(19, AnimalStatus.Pending, "tester");
        var existing = repository.Animals[19];
        existing.RangeKind = RangeKindCatalog.EndemicTo;
        existing.RangeRegion = "Lord Howe Island";
        existing.DangerLevel = "Mild";
        existing.ActivityPattern = "Diurnal";
        existing.Skittishness = "Low";
        existing.HandlingOk = false;
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TesterKey,
            JsonContent.Create(new
            {
                commonName = "Tester animal",
                iucnStatus = IucnStatusCatalog.LeastConcern,
                habitatTypes = new[] { "forest" },
                rangeRegion = "Lord Howe Island",
                rangeKind = RangeKindCatalog.EndemicTo,
                dangerLevel = "not-a-value",
                activityPattern = "not-a-value",
                skittishness = "not-a-value",
                handlingOk = true
            }));

        using var createResponse = await client.SendAsync(createRequest);
        using var createdDocument = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.Equal(JsonValueKind.Null, createdDocument.RootElement.GetProperty("dangerLevel").ValueKind);
        Assert.Equal(JsonValueKind.Null, createdDocument.RootElement.GetProperty("activityPattern").ValueKind);
        Assert.Equal(JsonValueKind.Null, createdDocument.RootElement.GetProperty("skittishness").ValueKind);
        Assert.Equal(JsonValueKind.Null, createdDocument.RootElement.GetProperty("handlingOk").ValueKind);

        using var endemicKindRequest = CreateRequest(HttpMethod.Put, "/api/animals/19", ApiFactory.TesterKey,
            JsonContent.Create(new
            {
                commonName = "Tester animal updated",
                iucnStatus = IucnStatusCatalog.LeastConcern,
                habitatTypes = new[] { "forest" },
                rangeRegion = "south  island",
                rangeKind = RangeKindCatalog.EndemicTo,
                dangerLevel = "Dangerous",
                activityPattern = "Nocturnal",
                skittishness = "High",
                handlingOk = true
            }));

        using var endemicKindResponse = await client.SendAsync(endemicKindRequest);
        using var endemicKindDocument = JsonDocument.Parse(await endemicKindResponse.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, endemicKindResponse.StatusCode);
        Assert.Equal(RangeKindCatalog.EndemicTo, endemicKindDocument.RootElement.GetProperty("rangeKind").GetString());
        Assert.Equal("South Island", endemicKindDocument.RootElement.GetProperty("rangeRegion").GetString());
        Assert.Equal("Mild", endemicKindDocument.RootElement.GetProperty("dangerLevel").GetString());

        using var omittedKindRequest = CreateRequest(HttpMethod.Put, "/api/animals/19", ApiFactory.TesterKey,
            JsonContent.Create(new
            {
                commonName = "Tester animal updated",
                iucnStatus = IucnStatusCatalog.LeastConcern,
                habitatTypes = new[] { "forest" },
                rangeRegion = "north  island",
                dangerLevel = "Dangerous",
                activityPattern = "Nocturnal",
                skittishness = "High",
                handlingOk = true
            }));
        using var omittedKindResponse = await client.SendAsync(omittedKindRequest);
        using var omittedKindDocument = JsonDocument.Parse(await omittedKindResponse.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, omittedKindResponse.StatusCode);
        Assert.Equal(RangeKindCatalog.EndemicTo,
            omittedKindDocument.RootElement.GetProperty("rangeKind").GetString());
        Assert.Equal("Mild", omittedKindDocument.RootElement.GetProperty("dangerLevel").GetString());

        using var updateRequest = CreateRequest(HttpMethod.Put, "/api/animals/19", ApiFactory.TesterKey,
            JsonContent.Create(new
            {
                commonName = "Tester animal updated",
                iucnStatus = IucnStatusCatalog.LeastConcern,
                habitatTypes = new[] { "forest" },
                rangeRegion = "north  island",
                rangeKind = RangeKindCatalog.FoundIn,
                dangerLevel = "Dangerous",
                activityPattern = "Nocturnal",
                skittishness = "High",
                handlingOk = true
            }));

        using var updateResponse = await client.SendAsync(updateRequest);
        using var updatedDocument = JsonDocument.Parse(await updateResponse.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        Assert.Equal(RangeKindCatalog.FoundIn, updatedDocument.RootElement.GetProperty("rangeKind").GetString());
        Assert.Equal(JsonValueKind.Null, updatedDocument.RootElement.GetProperty("isEndemic").ValueKind);
        Assert.Equal("Mild", updatedDocument.RootElement.GetProperty("dangerLevel").GetString());
        Assert.Equal("Diurnal", updatedDocument.RootElement.GetProperty("activityPattern").GetString());
        Assert.Equal("Low", updatedDocument.RootElement.GetProperty("skittishness").GetString());
        Assert.False(updatedDocument.RootElement.GetProperty("handlingOk").GetBoolean());
    }

    [Fact]
    public async Task Admin_cannot_write_invalid_game_fact_or_range_kind_values()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        var invalidBodies = new object[]
        {
            new { dangerLevel = "harmless" },
            new { activityPattern = "cathemeral" },
            new { skittishness = "high" },
            new { rangeKind = "endemic_to" },
            new { handlingOk = "yes" }
        };
        repository.AddAnimal(20, AnimalStatus.Approved);

        foreach (var invalidFields in invalidBodies)
        {
            var body = new Dictionary<string, object?>
            {
                ["commonName"] = "Invalid animal",
                ["iucnStatus"] = IucnStatusCatalog.LeastConcern,
                ["habitatTypes"] = new[] { "forest" },
                ["rangeAreas"] = new[] { "africa" },
                ["rangeRegion"] = "Africa"
            };
            foreach (var property in invalidFields.GetType().GetProperties())
            {
                body[JsonNamingPolicy.CamelCase.ConvertName(property.Name)] = property.GetValue(invalidFields);
            }

            using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
                JsonContent.Create(body));
            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            using var updateRequest = CreateRequest(HttpMethod.Put, "/api/animals/20", ApiFactory.TestKey,
                JsonContent.Create(body));
            using var updateResponse = await client.SendAsync(updateRequest);
            Assert.Equal(HttpStatusCode.BadRequest, updateResponse.StatusCode);
        }

        Assert.Empty(repository.CreateRequests);
        Assert.Empty(repository.UpdateRequests);
    }

    [Fact]
    public async Task Endemic_place_suggestions_are_admin_only_sorted_distinct_and_not_cached()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Approved);
        repository.Animals[1].RangeKind = RangeKindCatalog.EndemicTo;
        repository.Animals[1].RangeRegion = "Zanzibar";
        repository.AddAnimal(2, AnimalStatus.Pending);
        repository.Animals[2].RangeKind = RangeKindCatalog.EndemicTo;
        repository.Animals[2].RangeRegion = "Madagascar";
        repository.AddAnimal(3, AnimalStatus.Rejected);
        repository.Animals[3].RangeKind = RangeKindCatalog.EndemicTo;
        repository.Animals[3].RangeRegion = "Zanzibar";
        repository.AddAnimal(4, AnimalStatus.Approved);
        repository.Animals[4].RangeKind = RangeKindCatalog.FoundIn;
        repository.Animals[4].RangeRegion = "Not an endemic place";
        repository.AddAnimal(5, AnimalStatus.Approved);
        repository.Animals[5].RangeKind = RangeKindCatalog.EndemicTo;
        repository.Animals[5].RangeRegion = "São Tomé";
        repository.AddAnimal(6, AnimalStatus.Approved);
        repository.Animals[6].RangeKind = RangeKindCatalog.EndemicTo;
        repository.Animals[6].RangeRegion = "";
        repository.AddAnimal(7, AnimalStatus.Approved);
        repository.Animals[7].RangeKind = RangeKindCatalog.EndemicTo;
        repository.Animals[7].RangeRegion = "south africa, lesotho And Eswatini";
        repository.AddAnimal(8, AnimalStatus.Approved);
        repository.Animals[8].RangeKind = RangeKindCatalog.EndemicTo;
        repository.Animals[8].RangeRegion = "South Africa, Lesotho and Eswatini";
        repository.AddAnimal(9, AnimalStatus.Approved);
        repository.Animals[9].RangeKind = RangeKindCatalog.EndemicTo;
        repository.Animals[9].RangeRegion = "buru And The sula islands";
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var anonymousResponse = await client.GetAsync("/api/form-options/endemic-places");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        using var request = CreateRequest(HttpMethod.Get, "/api/form-options/endemic-places", ApiFactory.TestKey);
        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(new[]
            {
                "Buru and the Sula Islands", "Madagascar", "South Africa, Lesotho and Eswatini", "São Tomé",
                "Zanzibar"
            },
            document.RootElement.EnumerateArray().Select(place => place.GetString()).ToArray());

        using var optionsResponse = await client.GetAsync("/api/form-options");
        using var optionsDocument = JsonDocument.Parse(await optionsResponse.Content.ReadAsStringAsync());
        Assert.False(optionsDocument.RootElement.TryGetProperty("endemicPlaces", out _));
        Assert.False(optionsDocument.RootElement.TryGetProperty("rangeCountries", out _));
    }

    [Fact]
    public async Task Endemic_place_suggestions_return_an_empty_array_without_endemic_animals()
    {
        using var host = new TestHost(new FakeAnimalRepository());
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Get, "/api/form-options/endemic-places", ApiFactory.TestKey);

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(document.RootElement.EnumerateArray());
    }

    [Fact]
    public async Task Animal_create_ignores_client_supplied_iucn_provenance_fields()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            new StringContent("""
                {"commonName":"Test animal","habitat":"Habitat","habitatTypes":["forest"],
                 "rangeRegion":"Region","rangeAreas":["africa"],"iucnStatus":"endangered","iucnTaxonId":15951,
                 "iucnStatusSource":"iucn-red-list","iucnAssessmentYear":2021,"iucnRedListVersion":"2026-2"}
                """, Encoding.UTF8, "application/json"));

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var created = document.RootElement;

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("endangered", repository.CreateRequests.Single().IucnStatus);
        Assert.Equal(15951, repository.CreateRequests.Single().IucnTaxonId);
        Assert.Equal(JsonValueKind.Null, created.GetProperty("iucnStatusSource").ValueKind);
        Assert.Equal(JsonValueKind.Null, created.GetProperty("iucnAssessmentYear").ValueKind);
        Assert.Equal(JsonValueKind.Null, created.GetProperty("iucnRedListVersion").ValueKind);
    }

    [Fact]
    public async Task Create_refreshes_iucn_before_returning_the_saved_animal()
    {
        var repository = new FakeAnimalRepository();
        var service = new TestIucnStatusService { TokenConfigured = true };
        var refreshedIds = new List<int>();
        service.Refresh = (id, _, _) =>
        {
            refreshedIds.Add(id);
            var animal = repository.Animals[id];
            animal.IucnTaxonId = 15951;
            animal.IucnStatusSource = "iucn-red-list";
            animal.IucnAssessmentYear = 2024;
            animal.IucnAssessmentId = 702;
            animal.IucnRedListVersion = "2026-2";
            return Task.FromResult(new IucnRefreshResult(IucnRefreshOutcome.Updated));
        };
        using var host = new TestHost(repository, iucnStatusService: service);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            AnimalRequestContent("least concern", omitIucnStatus: false));

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = document.RootElement.GetProperty("id").GetInt32();
        Assert.Equal([id], refreshedIds);
        Assert.Equal("iucn-red-list", document.RootElement.GetProperty("iucnStatusSource").GetString());
        Assert.Equal(2024, document.RootElement.GetProperty("iucnAssessmentYear").GetInt32());
        Assert.Equal("2026-2", document.RootElement.GetProperty("iucnRedListVersion").GetString());
        Assert.Equal($"https://www.iucnredlist.org/species/{document.RootElement.GetProperty("iucnTaxonId").GetInt32()}/702",
            document.RootElement.GetProperty("iucnAssessmentUrl").GetString());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, true)]
    public async Task Create_without_iucn_status_returns_required_validation_problem(
        string? iucnStatus, bool omitIucnStatus)
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            AnimalRequestContent(iucnStatus, omitIucnStatus));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("IUCN status is required.", await response.Content.ReadAsStringAsync());
        Assert.Empty(repository.CreateRequests);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, true)]
    public async Task Update_without_iucn_status_returns_required_validation_problem_without_writing(
        string? iucnStatus, bool omitIucnStatus)
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(17, AnimalStatus.Approved);
        repository.Animals[17].IucnStatus = "endangered";
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Put, "/api/animals/17", ApiFactory.TestKey,
            AnimalRequestContent(iucnStatus, omitIucnStatus));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("IUCN status is required.", await response.Content.ReadAsStringAsync());
        Assert.Empty(repository.UpdateRequests);
        Assert.Equal("endangered", repository.Animals[17].IucnStatus);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("Unknown")]
    [InlineData("a made-up status")]
    public async Task Create_with_an_unrecognized_iucn_status_returns_validation_problem(string iucnStatus)
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            AnimalRequestContent(iucnStatus, omitIucnStatus: false));

        using var response = await client.SendAsync(request);
        var message = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "IUCN status must be one of: least concern, near threatened, vulnerable, endangered, " +
            "critically endangered, extinct in the wild, extinct, data deficient, not evaluated.",
            message);
        Assert.Empty(repository.CreateRequests);
    }

    [Fact]
    public async Task Create_trims_and_stores_a_valid_iucn_status_lowercase()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            AnimalRequestContent("  Least Concern  ", omitIucnStatus: false));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(IucnStatusCatalog.LeastConcern, repository.CreateRequests.Single().IucnStatus);
    }

    [Fact]
    public async Task Create_and_update_round_trip_canonical_measurements()
    {
        var repository = new FakeAnimalRepository();
        var iucnRefreshQueue = new FakeIucnRefreshQueue();
        using var host = new TestHost(repository, iucnRefreshQueue: iucnRefreshQueue);
        var client = host.CreateClient();
        var create = new CreateAnimalRequest
        {
            CommonName = "Canonical animal",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Dense rainforest",
            HabitatTypes = ["forest"],
            RangeRegion = "Central Africa",
            RangeAreas = ["africa"],
            LengthMmMin = 12.34m,
            LengthMmMax = 56.78m,
            WingspanMmMin = 78.9m,
            WingspanMmMax = 123.45m,
            LegSpanMmMin = 245.67m,
            LegSpanMmMax = 300m,
            HeightMmMin = 9.01m,
            HeightMmMax = 10.02m,
            WeightGramsMin = 2m,
            WeightGramsMax = 136000000m,
            LifespanMonthsMin = 0.1m,
            LifespanMonthsMax = 99999.9m
        };
        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(create));
        using var created = await client.SendAsync(createRequest);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var createdAnimal = createdDocument.RootElement;
        AssertCanonicalMeasurements(createdAnimal, 12.34m, 56.78m, 78.9m, 123.45m, 245.67m, 300m, 9.01m,
            10.02m, 2m, 136000000m, 0.1m, 99999.9m);
        var id = createdAnimal.GetProperty("id").GetInt32();
        Assert.Equal([id], iucnRefreshQueue.AnimalIds);

        var update = new CreateAnimalRequest
        {
            CommonName = "Updated canonical animal",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Dense rainforest",
            HabitatTypes = ["forest"],
            RangeRegion = "Central Africa",
            RangeAreas = ["africa"],
            LengthMmMin = 87.65m,
            LengthMmMax = 98.76m,
            WingspanMmMin = 111.11m,
            WingspanMmMax = 222.22m,
            LegSpanMmMin = 333.33m,
            LegSpanMmMax = 444.44m,
            HeightMmMin = 1.23m,
            HeightMmMax = 4.56m,
            WeightGramsMin = 0.001m,
            WeightGramsMax = 2000.005m,
            LifespanMonthsMin = 1.1m,
            LifespanMonthsMax = 12.9m
        };
        using var updateRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            JsonContent.Create(update));
        using var updated = await client.SendAsync(updateRequest);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var updatedDocument = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        AssertCanonicalMeasurements(updatedDocument.RootElement, 87.65m, 98.76m, 111.11m, 222.22m, 333.33m,
            444.44m, 1.23m, 4.56m, 0.001m, 2000.005m, 1.1m, 12.9m);
        Assert.Equal([id, id], iucnRefreshQueue.AnimalIds);
    }

    [Fact]
    public async Task Create_resolves_openverse_and_update_round_trips_image_credits()
    {
        const string imageId = "550e8400-e29b-41d4-a716-446655440000";
        var handler = new FixtureHttpHandler();
        handler.Override($"openverse/{imageId}", $$"""
        {
          "url": "http://live.staticflickr.com/photo.jpg",
          "creator": "Openverse Creator",
          "foreign_landing_url": "http://openverse.org/image/{{imageId}}",
          "license": "by",
          "license_version": "2.0",
          "license_url": "http://creativecommons.org/licenses/by/2.0/"
        }
        """);
        var clientHttp = new HttpClient(handler) { BaseAddress = new Uri("https://api.openverse.org/") };
        var imageLookup = new ImageCreditLookup(clientHttp,
            new MediaSettings { AllowedHosts = ["live.staticflickr.com"] });
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository, imageCreditLookup: imageLookup);
        var client = host.CreateClient();
        var create = new CreateAnimalRequest
        {
            CommonName = "Openverse animal",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Open woodland",
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            RangeAreas = ["africa"],
            Images =
            [
                new CreateAnimalImageRequest
                {
                    Kind = "unspecified",
                    Url = $"https://openverse.org/image/{imageId}",
                    Attribution = "Client supplied attribution",
                    LicenseName = "GNU Free Documentation License",
                    LicenseUrl = "https://example.org/client-license",
                    FocusX = 50,
                    FocusY = 50
                }
            ]
        };

        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(create));
        using var created = await client.SendAsync(createRequest);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id")
            .GetInt32();
        var createdImage = Assert.Single(repository.CreateRequests).Images;
        Assert.Equal("https://live.staticflickr.com/photo.jpg", createdImage[0].Url);
        Assert.Equal("Openverse Creator", createdImage[0].Attribution);
        Assert.Equal($"https://openverse.org/image/{imageId}", createdImage[0].SourcePageUrl);
        Assert.Equal("CC BY 2.0", createdImage[0].LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by/2.0/", createdImage[0].LicenseUrl);
        Assert.Equal(imageId, repository.Images[id][0].OpenverseId);

        var update = new CreateAnimalRequest
        {
            CommonName = "Openverse animal updated",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Open woodland",
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            RangeAreas = ["africa"],
            Images =
            [
                new CreateAnimalImageRequest
                {
                    Kind = "unspecified",
                    Url = createdImage[0].Url,
                    Attribution = "Edited photographer",
                    SourcePageUrl = createdImage[0].SourcePageUrl,
                    LicenseName = "cc by 4.0",
                    LicenseUrl = "https://example.org/client-license"
                }
            ]
        };
        using var updateRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            JsonContent.Create(update));
        using var updated = await client.SendAsync(updateRequest);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        using var getImagesRequest = CreateRequest(HttpMethod.Get, $"/api/animals/{id}/images", ApiFactory.TestKey);
        using var imagesResponse = await client.SendAsync(getImagesRequest);
        var updatedImage = Assert.Single(await imagesResponse.Content.ReadFromJsonAsync<List<AnimalImage>>() ?? []);
        Assert.Equal("https://live.staticflickr.com/photo.jpg", updatedImage.Url);
        Assert.Equal("Edited photographer", updatedImage.Attribution);
        Assert.Equal("https://openverse.org/image/" + imageId, updatedImage.SourcePageUrl);
        Assert.Equal("CC BY 4.0", updatedImage.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by/4.0/", updatedImage.LicenseUrl);
        Assert.Equal(imageId, updatedImage.OpenverseId);
        Assert.Single(handler.RequestedKeys);
    }

    [Fact]
    public async Task Create_rejects_raw_commons_and_thumbnail_duplicates_before_lookup()
    {
        var repository = new FakeAnimalRepository();
        var handler = new FixtureHttpHandler();
        using var lookupClient = new HttpClient(handler);
        var imageLookup = new ImageCreditLookup(lookupClient,
            new MediaSettings { AllowedHosts = ["upload.wikimedia.org"] });
        using var host = new TestHost(repository, imageCreditLookup: imageLookup);
        var client = host.CreateClient();
        var requestBody = CreateAnimalRequestWithImages(
            "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg",
            "https://upload.wikimedia.org/wikipedia/commons/thumb/1/12/Okapi.jpg/320px-Okapi.jpg");
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(requestBody));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Photos 1 and 2 are the same photo. Remove one of them.",
            await response.Content.ReadAsStringAsync());
        Assert.Empty(repository.CreateRequests);
        Assert.Empty(handler.RequestedKeys);
    }

    [Fact]
    public async Task Create_accepts_two_different_photos()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        var requestBody = CreateAnimalRequestWithImages(
            "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg",
            "https://upload.wikimedia.org/wikipedia/commons/2/21/Forest_giraffe.jpg");
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(requestBody));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(2, repository.CreateRequests.Single().Images.Count);
    }

    [Fact]
    public async Task Create_rejects_the_same_openverse_photo_twice_before_lookup()
    {
        const string imageId = "550e8400-e29b-41d4-a716-446655440000";
        var handler = new FixtureHttpHandler();
        using var lookupClient = new HttpClient(handler);
        var imageLookup = new ImageCreditLookup(lookupClient,
            new MediaSettings { AllowedHosts = ["upload.wikimedia.org"] });
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository, imageCreditLookup: imageLookup);
        var client = host.CreateClient();
        var openverseUrl = "https://openverse.org/image/" + imageId;
        var requestBody = CreateAnimalRequestWithImages(openverseUrl, openverseUrl);
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(requestBody));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Photos 1 and 2 are the same photo. Remove one of them.",
            await response.Content.ReadAsStringAsync());
        Assert.Empty(repository.CreateRequests);
        Assert.Empty(handler.RequestedKeys);
    }

    [Fact]
    public async Task Update_rejects_raw_commons_and_thumbnail_duplicates_before_lookup()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Approved);
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        var requestBody = CreateAnimalRequestWithImages(
            "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg",
            "https://upload.wikimedia.org/wikipedia/commons/thumb/1/12/Okapi.jpg/320px-Okapi.jpg");
        using var request = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            JsonContent.Create(requestBody));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Photos 1 and 2 are the same photo. Remove one of them.",
            await response.Content.ReadAsStringAsync());
        Assert.Empty(repository.UpdateRequests);
    }

    [Fact]
    public async Task Create_rejects_duplicates_that_only_match_after_openverse_resolution()
    {
        const string imageId = "550e8400-e29b-41d4-a716-446655440000";
        const string commonsUrl = "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg";
        var handler = new FixtureHttpHandler();
        handler.Override($"openverse/{imageId}", $$"""
        {
          "url": "{{commonsUrl}}",
          "creator": "Photographer",
          "foreign_landing_url": "https://openverse.org/image/{{imageId}}",
          "license": "by-sa",
          "license_version": "4.0",
          "license_url": "https://creativecommons.org/licenses/by-sa/4.0/"
        }
        """);
        handler.Override("commons/File_Okapi.jpg", CommonsImageInfo("CC BY-SA 4.0",
            "https://creativecommons.org/licenses/by-sa/4.0/"));
        var imageLookup = new ImageCreditLookup(new HttpClient(handler)
            { BaseAddress = new Uri("https://api.openverse.org/") },
            new MediaSettings { AllowedHosts = ["upload.wikimedia.org"] });
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository, imageCreditLookup: imageLookup);
        var client = host.CreateClient();
        var requestBody = CreateAnimalRequestWithImages("https://openverse.org/image/" + imageId, commonsUrl);
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(requestBody));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Photos 1 and 2 are the same photo. Remove one of them.",
            await response.Content.ReadAsStringAsync());
        Assert.Empty(repository.CreateRequests);
        Assert.Equal([$"openverse/{imageId}", "commons/File_Okapi.jpg", "commons/File_Okapi.jpg"],
            handler.RequestedKeys);
    }

    [Fact]
    public async Task Create_and_update_reject_no_derivatives_images_before_writing()
    {
        const string imageId = "550e8400-e29b-41d4-a716-446655440000";
        var handler = new FixtureHttpHandler();
        handler.Override($"openverse/{imageId}", $$"""
        {
          "url": "https://live.staticflickr.com/photo.jpg",
          "license": "by-nd",
          "license_version": "2.0"
        }
        """);
        var imageLookup = new ImageCreditLookup(
            new HttpClient(handler) { BaseAddress = new Uri("https://api.openverse.org/") },
            new MediaSettings { AllowedHosts = ["live.staticflickr.com"] });
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Approved);
        using var host = new TestHost(repository, imageCreditLookup: imageLookup);
        var client = host.CreateClient();
        var requestBody = new CreateAnimalRequest
        {
            CommonName = "Rejected ND animal",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Coastal forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Coast",
            RangeAreas = ["africa"],
            Images =
            [
                new CreateAnimalImageRequest
                {
                    Kind = "unspecified",
                    Url = $"https://openverse.org/image/{imageId}",
                    FocusX = 50,
                    FocusY = 50
                }
            ]
        };

        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(requestBody));
        using var createResponse = await client.SendAsync(createRequest);
        using var updateRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            JsonContent.Create(requestBody));
        using var updateResponse = await client.SendAsync(updateRequest);

        Assert.Equal(HttpStatusCode.BadRequest, createResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, updateResponse.StatusCode);
        var createError = await createResponse.Content.ReadAsStringAsync();
        var updateError = await updateResponse.Content.ReadAsStringAsync();
        Assert.StartsWith("Photo 1 (550e8400-e29b-41d4-a716-446655440000): ", createError);
        Assert.EndsWith(ImageCreditLookup.NoDerivativesMessage, createError);
        Assert.StartsWith("Photo 1 (550e8400-e29b-41d4-a716-446655440000): ", updateError);
        Assert.EndsWith(ImageCreditLookup.NoDerivativesMessage, updateError);
        Assert.Empty(repository.CreateRequests);
        Assert.Empty(repository.UpdateRequests);
        Assert.Empty(repository.UpdatedIds);
        Assert.Equal("Animal 1", repository.Animals[1].CommonName);
    }

    [Theory]
    [InlineData("CC BY 2.0", "https://creativecommons.org/licenses/by/2.0/", "CC BY 2.0",
        "https://creativecommons.org/licenses/by/2.0/")]
    [InlineData("CC BY-NC 4.0", "https://creativecommons.org/licenses/by-nc/4.0/", "CC BY-NC 4.0",
        "https://creativecommons.org/licenses/by-nc/4.0/")]
    [InlineData("CC BY-SA 3.0 de", "https://creativecommons.org/licenses/by-sa/3.0/de/", "CC BY-SA 3.0 de",
        "https://creativecommons.org/licenses/by-sa/3.0/de/")]
    [InlineData("CC0", "https://creativecommons.org/publicdomain/zero/1.0/", "CC0",
        "https://creativecommons.org/publicdomain/zero/1.0/")]
    [InlineData("Public domain", "", "Public domain", null)]
    public async Task Create_persists_server_verified_license_data_for_allowed_commons_photos(
        string licenseName, string licenseUrl, string expectedName, string? expectedUrl)
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Okapi.jpg", CommonsImageInfo(licenseName, licenseUrl));
        var imageLookup = new ImageCreditLookup(
            new HttpClient(handler) { BaseAddress = new Uri("https://api.openverse.org/") },
            new MediaSettings { AllowedHosts = ["upload.wikimedia.org"] });
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository, imageCreditLookup: imageLookup);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Verified licence",
                IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Forest",
                HabitatTypes = ["forest"],
                RangeRegion = "Africa",
                RangeAreas = ["africa"],
                Images =
                [
                    new CreateAnimalImageRequest
                    {
                        Kind = "unspecified",
                        Url = "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg",
                        Attribution = "Client photographer",
                        SourcePageUrl = "https://example.org/client-source",
                        LicenseName = "GFDL 1.2",
                        LicenseUrl = "https://www.gnu.org/licenses/fdl-1.2.html",
                        FocusX = 45,
                        FocusY = 55
                    }
                ]
            }));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var animalId = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("id")
            .GetInt32();
        var image = Assert.Single(repository.Images[animalId]);
        Assert.Equal(expectedName, image.LicenseName);
        Assert.Equal(expectedUrl, image.LicenseUrl);
        Assert.Equal("Photographer", image.Attribution);
        Assert.Equal("https://commons.wikimedia.org/wiki/File:Okapi.jpg", image.SourcePageUrl);
        Assert.Null(image.OpenverseId);
        Assert.Single(handler.RequestedUris);
    }

    [Theory]
    [InlineData("GFDL 1.2", "", "GFDL 1.2")]
    [InlineData("Attribution", "", "Attribution")]
    [InlineData("No restrictions", "", "No restrictions")]
    [InlineData("", "", "unknown")]
    public async Task Create_rejects_disallowed_or_missing_licenses_without_repository_writes(
        string licenseName, string licenseUrl, string messageName)
    {
        var handler = new FixtureHttpHandler();
        handler.Override("commons/File_Okapi.jpg", CommonsImageInfo(licenseName, licenseUrl));
        var imageLookup = new ImageCreditLookup(
            new HttpClient(handler) { BaseAddress = new Uri("https://api.openverse.org/") },
            new MediaSettings { AllowedHosts = ["upload.wikimedia.org"] });
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository, imageCreditLookup: imageLookup);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Rejected licence",
                IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Forest",
                HabitatTypes = ["forest"],
                RangeRegion = "Africa",
                RangeAreas = ["africa"],
                Images =
                [
                    new CreateAnimalImageRequest
                    {
                        Kind = "unspecified",
                        Url = "https://upload.wikimedia.org/wikipedia/commons/1/12/Okapi.jpg",
                        LicenseName = "CC BY 4.0",
                        LicenseUrl = "https://creativecommons.org/licenses/by/4.0/",
                        FocusX = 50,
                        FocusY = 50
                    }
                ]
            }));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadAsStringAsync();
        Assert.StartsWith("Photo 1 (Okapi.jpg): ", error);
        Assert.EndsWith(
            $"This photo's licence ({messageName}) can't be used. Allowed are CC0, Public domain, CC BY, CC BY-SA, CC BY-NC or CC BY-NC-SA.",
            error);
        Assert.Empty(repository.CreateRequests);
        Assert.Empty(repository.Animals);
    }

    [Fact]
    public async Task Create_rejects_bare_third_party_photo_urls_without_repository_writes()
    {
        var repository = new FakeAnimalRepository();
        var imageLookup = new ImageCreditLookup(
            new HttpClient(new FixtureHttpHandler()) { BaseAddress = new Uri("https://api.openverse.org/") },
            new MediaSettings { AllowedHosts = ["live.staticflickr.com"] });
        using var host = new TestHost(repository, imageCreditLookup: imageLookup);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Unverified photo",
                IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Forest",
                HabitatTypes = ["forest"],
                RangeRegion = "Africa",
                RangeAreas = ["africa"],
                Images =
                [
                    new CreateAnimalImageRequest
                    {
                        Kind = "unspecified",
                        Url = "https://live.staticflickr.com/photo.jpg",
                        FocusX = 50,
                        FocusY = 50
                    }
                ]
            }));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadAsStringAsync();
        Assert.StartsWith("Photo 1 (photo.jpg): ", error);
        Assert.EndsWith(ImageCreditLookup.UnsupportedSourceMessage, error);
        Assert.Empty(repository.CreateRequests);
        Assert.Empty(repository.Animals);
    }

    [Fact]
    public async Task Older_clients_can_create_and_update_without_leg_span_fields()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            new StringContent("""{"commonName":"Legacy animal","iucnStatus":"least concern","habitat":"Habitat","habitatTypes":["forest"],"rangeRegion":"Range","rangeAreas":["africa"]}""", Encoding.UTF8,
                "application/json"));
        using var created = await client.SendAsync(createRequest);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var createdAnimal = createdDocument.RootElement;
        AssertLegSpan(createdAnimal, null, null);
        var id = createdAnimal.GetProperty("id").GetInt32();

        using var updateRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            new StringContent("""{"commonName":"Legacy animal updated","iucnStatus":"least concern","habitat":"Habitat","habitatTypes":["forest"],"rangeRegion":"Range","rangeAreas":[]}""", Encoding.UTF8,
                "application/json"));
        using var updated = await client.SendAsync(updateRequest);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var updatedDocument = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        AssertLegSpan(updatedDocument.RootElement, null, null);
    }

    [Fact]
    public async Task List_and_detail_reads_include_leg_span_values_and_nulls()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Approved);
        repository.Animals[1].LegSpanMmMin = 123.45m;
        repository.Animals[1].LegSpanMmMax = 678.9m;
        repository.AddAnimal(2, AnimalStatus.Approved);
        repository.AllResult = [repository.Animals[1], repository.Animals[2]];
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var listResponse = await client.GetAsync("/api/animals");

        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        using var listDocument = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync());
        var listedAnimals = listDocument.RootElement.EnumerateArray().ToArray();
        Assert.Equal(2, listedAnimals.Length);
        AssertLegSpan(listedAnimals[0], 123.45m, 678.9m);
        AssertLegSpan(listedAnimals[1], null, null);

        foreach (var (id, min, max) in new (int Id, decimal? Min, decimal? Max)[]
                 { (1, 123.45m, 678.9m), (2, null, null) })
        {
            using var detailResponse = await client.GetAsync($"/api/animals/{id}");

            Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
            using var detailDocument = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync());
            AssertLegSpan(detailDocument.RootElement, min, max);
        }
    }

    [Fact]
    public async Task Invalid_leg_span_range_is_rejected_before_repository_calls()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Invalid leg span",
                IucnStatus = IucnStatusCatalog.LeastConcern,
                LegSpanMmMin = 500m,
                LegSpanMmMax = 100m
            }));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Leg span", await response.Content.ReadAsStringAsync());
        Assert.Empty(repository.CreateRoles);
        Assert.Empty(repository.Animals);
    }

    [Fact]
    public async Task Habitat_types_round_trip_in_order_and_are_required()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Habitat animal", Habitat = "Aquatic", HabitatTypes = ["ocean", "freshwater"],
                IucnStatus = IucnStatusCatalog.LeastConcern,
                RangeRegion = "Worldwide", RangeAreas = ["worldwide"]
            }));
        using var created = await client.SendAsync(createRequest);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = createdDocument.RootElement.GetProperty("id").GetInt32();
        Assert.Equal(["ocean", "freshwater"], createdDocument.RootElement.GetProperty("habitatTypes")
            .EnumerateArray().Select(habitatType => habitatType.GetString()));

        using var updateRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Habitat animal", Habitat = "Aquatic", HabitatTypes = ["forest", "savanna"],
                IucnStatus = IucnStatusCatalog.LeastConcern,
                RangeRegion = "Worldwide", RangeAreas = ["africa"]
            }));
        using var updated = await client.SendAsync(updateRequest);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var updatedDocument = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        Assert.Equal(["forest", "savanna"], updatedDocument.RootElement.GetProperty("habitatTypes")
            .EnumerateArray().Select(habitatType => habitatType.GetString()));

        using var clearRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Habitat animal", Habitat = "Aquatic", HabitatTypes = ["forest"],
                IucnStatus = IucnStatusCatalog.LeastConcern,
                RangeRegion = "Worldwide", RangeAreas = []
            }));
        using var cleared = await client.SendAsync(clearRequest);

        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        using var clearedDocument = JsonDocument.Parse(await cleared.Content.ReadAsStringAsync());
        Assert.Empty(clearedDocument.RootElement.GetProperty("rangeAreas").EnumerateArray());
        Assert.Equal(2, repository.UpdateRequests.Count);
    }

    [Theory]
    [InlineData(ApiFactory.TesterKey)]
    [InlineData(ApiFactory.TestKey)]
    public async Task Ten_photos_are_allowed_but_eleven_are_rejected_on_create_and_update(string apiKey)
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        var images = Enumerable.Range(0, 10).Select(index => new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = $"https://photos.example/{index}.jpg",
            FocusX = 50,
            FocusY = 50
        }).ToList();
        var requestBody = new CreateAnimalRequest
        {
            CommonName = "Ten photos",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            RangeAreas = ["africa"],
            Images = images
        };

        using var optionsResponse = await client.GetAsync("/api/form-options");
        using var optionsDocument = JsonDocument.Parse(await optionsResponse.Content.ReadAsStringAsync());
        Assert.Equal(10, optionsDocument.RootElement.GetProperty("maxImages").GetInt32());

        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", apiKey,
            JsonContent.Create(requestBody));
        using var created = await client.SendAsync(createRequest);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id")
            .GetInt32();
        Assert.Equal(10, repository.Images[id].Count);

        var tooMany = new CreateAnimalRequest
        {
            CommonName = "Eleven photos",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            RangeAreas = ["africa"],
            Images = images.Append(new CreateAnimalImageRequest
            {
                Kind = "unspecified",
                Url = "https://photos.example/extra.jpg",
                FocusX = 50,
                FocusY = 50
            }).ToList()
        };
        using var createTooManyRequest = CreateRequest(HttpMethod.Post, "/api/animals", apiKey,
            JsonContent.Create(tooMany));
        using var createTooMany = await client.SendAsync(createTooManyRequest);
        Assert.Equal(HttpStatusCode.BadRequest, createTooMany.StatusCode);
        Assert.Contains("An animal can have at most 10 photos.", await createTooMany.Content.ReadAsStringAsync());

        using var updateRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", apiKey,
            JsonContent.Create(requestBody));
        using var updated = await client.SendAsync(updateRequest);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(10, repository.Images[id].Count);

        using var updateTooManyRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", apiKey,
            JsonContent.Create(tooMany));
        using var updateTooMany = await client.SendAsync(updateTooManyRequest);
        Assert.Equal(HttpStatusCode.BadRequest, updateTooMany.StatusCode);
        Assert.Contains("An animal can have at most 10 photos.", await updateTooMany.Content.ReadAsStringAsync());
        Assert.Single(repository.CreateRequests);
        Assert.Single(repository.UpdateRequests);
    }

    [Fact]
    public async Task Update_returns_conflict_without_mutation_when_an_unchanged_photo_disappears()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Pending, "tester");
        repository.Images[1] =
        [
            new AnimalImage
            {
                Id = 41,
                AnimalId = 1,
                Kind = "unspecified",
                Url = "https://legacy.example/photo.jpg",
                LicenseName = "GNU Free Documentation License",
                LicenseUrl = "https://www.gnu.org/licenses/fdl-1.3.html",
                OpenverseId = "550e8400-e29b-41d4-a716-446655440000"
            }
        ];
        var originalName = repository.Animals[1].CommonName;
        repository.RemoveImageBeforeNextUpdate = true;
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TesterKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Stale edit",
                IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Forest",
                HabitatTypes = ["forest"],
                RangeRegion = "Africa",
                Images =
                [
                    new CreateAnimalImageRequest
                    {
                        Kind = "unspecified",
                        Url = "https://legacy.example/photo.jpg",
                        Attribution = "Edited photographer",
                        LicenseName = "GNU Free Documentation License"
                    }
                ]
            }));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("The photos changed while you were editing. Reload and try again.",
            await response.Content.ReadAsStringAsync());
        Assert.Equal(originalName, repository.Animals[1].CommonName);
        Assert.Empty(repository.UpdatedIds);
    }

    [Fact]
    public async Task Range_areas_and_unknown_facts_round_trip_and_can_be_replaced()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        var request = new CreateAnimalRequest
        {
            CommonName = "Structured range animal",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Central Africa",
            RangeAreas = ["africa", "indian ocean"],
            UnknownFacts = ["weight"]
        };

        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(request));
        using var created = await client.SendAsync(createRequest);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = createdDocument.RootElement.GetProperty("id").GetInt32();
        Assert.False(createdDocument.RootElement.TryGetProperty("rangeCountries", out _));
        Assert.Equal(["africa", "indian ocean"], createdDocument.RootElement.GetProperty("rangeAreas")
            .EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(["weight"], createdDocument.RootElement.GetProperty("unknownFacts")
            .EnumerateArray().Select(value => value.GetString()));

        repository.AllResult = [repository.Animals[id]];
        using var listResponse = await client.GetAsync("/api/animals");
        using var listDocument = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync());
        Assert.Equal(["weight"], Assert.Single(listDocument.RootElement.EnumerateArray())
            .GetProperty("unknownFacts").EnumerateArray().Select(value => value.GetString()));

        var update = new CreateAnimalRequest
        {
            CommonName = "Structured range animal",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Central Africa",
            RangeAreas = ["asia"],
            UnknownFacts = []
        };
        using var updateRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            JsonContent.Create(update));
        using var updated = await client.SendAsync(updateRequest);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var updatedDocument = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        Assert.False(updatedDocument.RootElement.TryGetProperty("rangeCountries", out _));
        Assert.Equal(["asia"], updatedDocument.RootElement.GetProperty("rangeAreas")
            .EnumerateArray().Select(value => value.GetString()));
        Assert.Empty(updatedDocument.RootElement.GetProperty("unknownFacts").EnumerateArray());
    }

    [Fact]
    public async Task Legacy_range_countries_are_ignored_on_create_and_update()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Approved);
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            new StringContent("""
                {"commonName":"Legacy create","iucnStatus":"least concern","habitat":"Forest","habitatTypes":["forest"],
                 "rangeRegion":"Africa","rangeAreas":["africa"],"rangeCountries":["ZZ"]}
                """, Encoding.UTF8, "application/json"));
        using var created = await client.SendAsync(createRequest);
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.False(createdDocument.RootElement.TryGetProperty("rangeCountries", out _));

        using var updateRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            new StringContent("""
                {"commonName":"Legacy update","iucnStatus":"least concern","habitat":"Forest","habitatTypes":["forest"],
                 "rangeRegion":"Africa","rangeAreas":["asia"],"rangeCountries":["ZZ"]}
                """, Encoding.UTF8, "application/json"));
        using var updated = await client.SendAsync(updateRequest);
        using var updatedDocument = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.False(updatedDocument.RootElement.TryGetProperty("rangeCountries", out _));
    }

    [Fact]
    public async Task Tester_cannot_set_game_facts_on_create_or_update()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Pending, "tester");
        repository.Animals[1].RangeAreas = ["asia"];
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TesterKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Tester entry",
                IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Forest",
                HabitatTypes = ["forest"],
                RangeRegion = "Asia",
                RangeAreas = ["AFRICA"]
            }));
        using var created = await client.SendAsync(createRequest);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Empty(repository.CreateRequests.Single().RangeAreas);

        using var updateRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TesterKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Tester edit",
                IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Forest",
                HabitatTypes = ["forest"],
                RangeRegion = "Asia",
                RangeAreas = ["unknown-area"]
            }));
        using var updated = await client.SendAsync(updateRequest);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(["asia"], repository.UpdateRequests.Single().RangeAreas);
    }

    [Fact]
    public async Task Admin_create_requires_range_areas_but_update_does_not()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Approved);
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        var request = new CreateAnimalRequest
        {
            CommonName = "Missing range area",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            RangeAreas = []
        };

        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(request));
        using var created = await client.SendAsync(createRequest);

        Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);
        using var problem = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        Assert.Contains("Choose at least one continent or ocean, or Worldwide.",
            problem.RootElement.GetProperty("errors").GetProperty("RangeAreas").EnumerateArray()
                .Select(error => error.GetString()));
        Assert.Empty(repository.CreateRequests);

        using var updateRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            JsonContent.Create(request));
        using var updated = await client.SendAsync(updateRequest);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Empty(repository.Animals[1].RangeAreas);
    }

    [Theory]
    [InlineData("habitatTypes", "Choose at least one habitat type.")]
    [InlineData("rangeRegion", "Range / region is required.")]
    public async Task Required_form_fields_are_rejected_on_post_and_put(string field, string message)
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Approved);
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put })
        {
            var requestBody = new Dictionary<string, object?>
            {
                ["commonName"] = "Required form test",
                ["iucnStatus"] = IucnStatusCatalog.LeastConcern,
                ["habitat"] = "Forest",
                ["habitatTypes"] = new[] { "forest" },
                ["rangeRegion"] = "Africa",
                ["rangeAreas"] = new[] { "africa" }
            };
            requestBody[field] = field switch
            {
                "habitatTypes" => Array.Empty<string>(),
                _ => " "
            };
            using var request = CreateRequest(method, method == HttpMethod.Post ? "/api/animals" : "/api/animals/1",
                ApiFactory.TestKey, JsonContent.Create(requestBody));
            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(message, await response.Content.ReadAsStringAsync());
        }

        Assert.Empty(repository.CreateRequests);
        Assert.Empty(repository.UpdateRequests);
    }

    [Fact]
    public async Task Habitat_text_can_be_omitted_from_post_and_put()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Approved);
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        var request = new CreateAnimalRequest
        {
            CommonName = "Habitat text optional",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            RangeAreas = ["africa"]
        };

        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(request));
        using var created = await client.SendAsync(createRequest);
        using var updateRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            JsonContent.Create(request));
        using var updated = await client.SendAsync(updateRequest);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Null(repository.CreateRequests.Single().Habitat);
        Assert.Null(repository.UpdateRequests.Single().Habitat);
        Assert.Null(repository.Animals[1].Habitat);
    }

    [Fact]
    public async Task Create_and_update_fail_without_writes_when_openverse_cannot_be_checked()
    {
        const string imageId = "550e8400-e29b-41d4-a716-446655440000";
        var handler = new FixtureHttpHandler();
        handler.FailNext($"openverse/{imageId}", HttpStatusCode.InternalServerError);
        handler.FailNext($"openverse/{imageId}", HttpStatusCode.InternalServerError);
        var imageLookup = new ImageCreditLookup(
            new HttpClient(handler) { BaseAddress = new Uri("https://api.openverse.org/") },
            new MediaSettings { AllowedHosts = ["live.staticflickr.com"] });
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Pending, "tester");
        using var host = new TestHost(repository, imageCreditLookup: imageLookup);
        var client = host.CreateClient();
        var requestBody = new CreateAnimalRequest
        {
            CommonName = "Unavailable image source",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            Images =
            [
                new CreateAnimalImageRequest
                {
                    Kind = "unspecified",
                    Url = $"https://openverse.org/image/{imageId}",
                    FocusX = 50,
                    FocusY = 50
                }
            ]
        };

        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TesterKey,
            JsonContent.Create(requestBody));
        using var created = await client.SendAsync(createRequest);
        Assert.Equal(HttpStatusCode.BadGateway, created.StatusCode);
        var createError = await created.Content.ReadAsStringAsync();
        Assert.StartsWith("Photo 1 (550e8400-e29b-41d4-a716-446655440000): ", createError);
        Assert.EndsWith(ImageCreditLookup.LicenseCheckUnavailableMessage, createError);

        using var updateRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TesterKey,
            JsonContent.Create(requestBody));
        using var updated = await client.SendAsync(updateRequest);
        Assert.Equal(HttpStatusCode.BadGateway, updated.StatusCode);
        var updateError = await updated.Content.ReadAsStringAsync();
        Assert.StartsWith("Photo 1 (550e8400-e29b-41d4-a716-446655440000): ", updateError);
        Assert.EndsWith(ImageCreditLookup.LicenseCheckUnavailableMessage, updateError);
        Assert.Empty(repository.CreateRequests);
        Assert.Empty(repository.UpdateRequests);
        Assert.Equal("Animal 1", repository.Animals[1].CommonName);
    }

    [Fact]
    public async Task Request_bodies_with_is_domesticated_are_accepted_but_the_property_is_not_returned()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        const string body = """{"commonName":"Legacy animal","iucnStatus":"least concern","habitat":"Forest","habitatTypes":["forest"],"rangeRegion":"Africa","rangeAreas":["africa"],"isDomesticated":true}""";

        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            new StringContent(body, Encoding.UTF8, "application/json"));
        using var created = await client.SendAsync(createRequest);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        Assert.False(createdDocument.RootElement.TryGetProperty("isDomesticated", out _));
        Assert.Null(typeof(Animal).GetProperty("IsDomesticated"));

        var id = createdDocument.RootElement.GetProperty("id").GetInt32();
        using var updateRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            new StringContent(body, Encoding.UTF8, "application/json"));
        using var updated = await client.SendAsync(updateRequest);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var updatedDocument = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        Assert.False(updatedDocument.RootElement.TryGetProperty("isDomesticated", out _));
    }

    [Fact]
    public async Task Invalid_or_duplicate_habitat_types_are_rejected_before_repository_calls()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        CreateAnimalRequest[] invalidRequests =
        [
            new()
            {
                CommonName = "Invalid habitat", IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Habitat", HabitatTypes = ["banana"],
                RangeRegion = "Range", RangeAreas = ["africa"]
            },
            new()
            {
                CommonName = "Duplicate habitat", IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Habitat", HabitatTypes = ["forest", "forest"],
                RangeRegion = "Range", RangeAreas = ["africa"]
            }
        ];

        foreach (var invalidRequest in invalidRequests)
        {
            using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
                JsonContent.Create(invalidRequest));
            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Empty(repository.CreateRoles);
        Assert.Empty(repository.Animals);
    }

    [Fact]
    public async Task Media_properties_sent_with_image_requests_are_ignored()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        const string imageUrl = "https://upload.wikimedia.org/example.jpg";
        const string body = """{"commonName":"Media request","iucnStatus":"least concern","habitat":"Habitat","habitatTypes":["forest"],"rangeRegion":"Region","rangeAreas":["africa"],"images":[{"kind":"male","url":"https://upload.wikimedia.org/example.jpg","caption":"Original caption","attribution":"Original credit","sourcePageUrl":"https://en.wikipedia.org/wiki/Example","focusX":25,"focusY":75,"media":{"src":"https://photos.example.com/image.webp","srcset":"https://photos.example.com/image.webp 480w","width":480,"height":320}}]}""";

        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            new StringContent(body, Encoding.UTF8, "application/json"));
        using var created = await client.SendAsync(createRequest);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt32();
        var createdImage = Assert.Single(Assert.Single(repository.CreateRequests).Images);
        Assert.Equal(imageUrl, createdImage.Url);
        Assert.Equal("Original caption", createdImage.Caption);
        Assert.Equal("Original credit", createdImage.Attribution);
        Assert.Null(typeof(CreateAnimalImageRequest).GetProperty("Media"));

        using var updateRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            new StringContent(body, Encoding.UTF8, "application/json"));
        using var updated = await client.SendAsync(updateRequest);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var updatedImage = Assert.Single(Assert.Single(repository.UpdateRequests).Images);
        Assert.Equal(imageUrl, updatedImage.Url);
        Assert.Equal("Original caption", updatedImage.Caption);
    }

    [Fact]
    public async Task Animal_media_work_is_signalled_only_after_successful_create_update_approve_and_delete()
    {
        var repository = new FakeAnimalRepository();
        var mediaQueue = new FakeMediaQueue();
        using var host = new TestHost(repository, mediaQueue: mediaQueue);
        var client = host.CreateClient();
        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TesterKey,
            new StringContent("""{"commonName":"Pending photo","iucnStatus":"least concern","habitat":"Forest","habitatTypes":["forest"],"rangeRegion":"Africa","images":[{"kind":"male","url":"https://upload.wikimedia.org/pending-a.jpg","focusX":20,"focusY":80}]}""", Encoding.UTF8,
                "application/json"));
        using var created = await client.SendAsync(createRequest);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt32();
        Assert.Equal(1, mediaQueue.Notifications);

        using var updateRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TesterKey,
            new StringContent("""{"commonName":"Pending photo edit","iucnStatus":"least concern","habitat":"Forest","habitatTypes":["forest"],"rangeRegion":"Africa","images":[{"kind":"male","url":"https://upload.wikimedia.org/pending-a.jpg","focusX":20,"focusY":80}]}""", Encoding.UTF8,
                "application/json"));
        using var updated = await client.SendAsync(updateRequest);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(2, mediaQueue.Notifications);

        using var addImageRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            new StringContent("""{"commonName":"Pending photo edit","iucnStatus":"least concern","habitat":"Forest","habitatTypes":["forest"],"rangeRegion":"Africa","rangeAreas":["africa"],"images":[{"kind":"male","url":"https://upload.wikimedia.org/pending-b.jpg","focusX":80,"focusY":20}]}""", Encoding.UTF8,
                "application/json"));
        using var addedImage = await client.SendAsync(addImageRequest);
        Assert.Equal(HttpStatusCode.OK, addedImage.StatusCode);
        Assert.Equal(3, mediaQueue.Notifications);

        using var approveRequest = CreateRequest(HttpMethod.Post, $"/api/admin/review/animals/{id}/approve",
            ApiFactory.TestKey);
        using var approved = await client.SendAsync(approveRequest);
        Assert.Equal(HttpStatusCode.NoContent, approved.StatusCode);
        Assert.Equal(4, mediaQueue.Notifications);

        using var approveAgainRequest = CreateRequest(HttpMethod.Post, $"/api/admin/review/animals/{id}/approve",
            ApiFactory.TestKey);
        using var approveAgain = await client.SendAsync(approveAgainRequest);
        Assert.Equal(HttpStatusCode.Conflict, approveAgain.StatusCode);

        using var rejectApprovedRequest = CreateRequest(HttpMethod.Post, $"/api/admin/review/animals/{id}/reject",
            ApiFactory.TestKey, JsonContent.Create(new { note = "Already approved" }));
        using var rejectApproved = await client.SendAsync(rejectApprovedRequest);
        Assert.Equal(HttpStatusCode.Conflict, rejectApproved.StatusCode);

        using var testerDeleteRequest = CreateRequest(HttpMethod.Delete, $"/api/animals/{id}", ApiFactory.TesterKey);
        using var testerDelete = await client.SendAsync(testerDeleteRequest);
        Assert.Equal(HttpStatusCode.Forbidden, testerDelete.StatusCode);
        Assert.Equal(4, mediaQueue.Notifications);

        using var invalidCreateRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            new StringContent("""{"commonName":"Invalid photo","iucnStatus":"least concern","habitat":"Habitat","habitatTypes":["banana"],"rangeRegion":"Range","rangeAreas":["africa"]}""", Encoding.UTF8,
                "application/json"));
        using var invalidCreated = await client.SendAsync(invalidCreateRequest);
        Assert.Equal(HttpStatusCode.BadRequest, invalidCreated.StatusCode);

        using var unknownUpdateRequest = CreateRequest(HttpMethod.Put, "/api/animals/999", ApiFactory.TestKey,
            new StringContent("""{"commonName":"Missing photo","iucnStatus":"least concern","habitat":"Habitat","habitatTypes":["forest"],"rangeRegion":"Range","rangeAreas":[]}""", Encoding.UTF8,
                "application/json"));
        using var unknownUpdated = await client.SendAsync(unknownUpdateRequest);
        Assert.Equal(HttpStatusCode.NotFound, unknownUpdated.StatusCode);

        using var rejectedCreateRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TesterKey,
            new StringContent("""{"commonName":"Rejected photo","iucnStatus":"least concern","habitat":"Habitat","habitatTypes":["forest"],"rangeRegion":"Range"}""", Encoding.UTF8,
                "application/json"));
        using var rejectedCreated = await client.SendAsync(rejectedCreateRequest);
        Assert.Equal(HttpStatusCode.Created, rejectedCreated.StatusCode);
        var rejectedId = JsonDocument.Parse(await rejectedCreated.Content.ReadAsStringAsync()).RootElement
            .GetProperty("id").GetInt32();
        Assert.Equal(5, mediaQueue.Notifications);

        using var rejectRequest = CreateRequest(HttpMethod.Post, $"/api/admin/review/animals/{rejectedId}/reject",
            ApiFactory.TestKey, JsonContent.Create(new { note = "Not ready" }));
        using var rejected = await client.SendAsync(rejectRequest);
        Assert.Equal(HttpStatusCode.NoContent, rejected.StatusCode);
        Assert.Equal(6, mediaQueue.Notifications);

        using var unknownDeleteRequest = CreateRequest(HttpMethod.Delete, "/api/animals/999", ApiFactory.TestKey);
        using var unknownDelete = await client.SendAsync(unknownDeleteRequest);
        Assert.Equal(HttpStatusCode.NotFound, unknownDelete.StatusCode);
        Assert.Equal(6, mediaQueue.Notifications);

        using var deleteRequest = CreateRequest(HttpMethod.Delete, $"/api/animals/{id}", ApiFactory.TestKey);
        using var deleted = await client.SendAsync(deleteRequest);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(7, mediaQueue.Notifications);
    }

    [Fact]
    public async Task New_photos_require_focus_and_focus_values_round_trip_on_animal_and_image_responses()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        const string imageUrl = "https://upload.wikimedia.org/wikipedia/commons/thumb/a/a0/Animal.jpg/320px-Animal.jpg?utm_source=form";

        var missingFocus = new CreateAnimalRequest
        {
            CommonName = "Focused animal",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            RangeAreas = ["africa"],
            Images = [new CreateAnimalImageRequest { Kind = "male", Url = imageUrl }]
        };
        using var missingFocusRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(missingFocus));
        using var missingFocusResponse = await client.SendAsync(missingFocusRequest);

        Assert.Equal(HttpStatusCode.BadRequest, missingFocusResponse.StatusCode);
        Assert.Equal("Tap the photo to set its focus point.", await missingFocusResponse.Content.ReadAsStringAsync());
        Assert.Empty(repository.CreateRequests);

        var create = new CreateAnimalRequest
        {
            CommonName = "Focused animal",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            RangeAreas = ["africa"],
            Images = [new CreateAnimalImageRequest { Kind = "male", Url = imageUrl, FocusX = 25, FocusY = 75 }]
        };
        using var createRequest = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(create));
        using var created = await client.SendAsync(createRequest);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = repository.Animals.Keys.Single();
        var storedImage = Assert.Single(repository.Images[id]);
        Assert.Equal(25, storedImage.FocusX);
        Assert.Equal(75, storedImage.FocusY);
        repository.AllResult = [repository.Animals[id]];

        using var listResponse = await client.GetAsync("/api/animals");
        using var animalList = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync());
        var animal = Assert.Single(animalList.RootElement.EnumerateArray());
        Assert.Equal(25, animal.GetProperty("thumbnailFocusX").GetInt32());
        Assert.Equal(75, animal.GetProperty("thumbnailFocusY").GetInt32());

        using var detailResponse = await client.GetAsync($"/api/animals/{id}");
        using var detailDocument = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync());
        Assert.Equal(25, detailDocument.RootElement.GetProperty("thumbnailFocusX").GetInt32());
        Assert.Equal(75, detailDocument.RootElement.GetProperty("thumbnailFocusY").GetInt32());

        using var imagesResponse = await client.GetAsync($"/api/animals/{id}/images");
        var returnedImage = Assert.Single(await imagesResponse.Content.ReadFromJsonAsync<List<AnimalImage>>() ?? []);
        Assert.Equal(25, returnedImage.FocusX);
        Assert.Equal(75, returnedImage.FocusY);

        var sameImage = new CreateAnimalRequest
        {
            CommonName = "Focused animal",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            Habitat = "Forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            RangeAreas = ["africa"],
            Images =
            [
                new CreateAnimalImageRequest
                {
                    Kind = "male",
                    Url = "https://upload.wikimedia.org/wikipedia/commons/thumb/a/a0/Animal.jpg/640px-Animal.jpg?utm_campaign=edit",
                    FocusX = 25,
                    FocusY = 75
                }
            ]
        };
        using var sameImageRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            JsonContent.Create(sameImage));
        using var sameImageResponse = await client.SendAsync(sameImageRequest);
        Assert.Equal(HttpStatusCode.OK, sameImageResponse.StatusCode);

        sameImage.Images[0].FocusX = null;
        sameImage.Images[0].FocusY = null;
        using var clearFocusRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            JsonContent.Create(sameImage));
        using var clearedFocus = await client.SendAsync(clearFocusRequest);
        Assert.Equal(HttpStatusCode.OK, clearedFocus.StatusCode);
        Assert.Null(Assert.Single(repository.Images[id]).FocusX);
        Assert.Null(Assert.Single(repository.Images[id]).FocusY);

        sameImage.Images[0].Url = "https://upload.wikimedia.org/new-photo.jpg";
        using var newImageRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            JsonContent.Create(sameImage));
        using var newImageResponse = await client.SendAsync(newImageRequest);
        Assert.Equal(HttpStatusCode.BadRequest, newImageResponse.StatusCode);
        Assert.Equal(2, repository.UpdateRequests.Count);

        sameImage.Images[0].FocusX = 40;
        sameImage.Images[0].FocusY = 15;
        using var focusedNewImageRequest = CreateRequest(HttpMethod.Put, $"/api/animals/{id}", ApiFactory.TestKey,
            JsonContent.Create(sameImage));
        using var focusedNewImage = await client.SendAsync(focusedNewImageRequest);
        Assert.Equal(HttpStatusCode.OK, focusedNewImage.StatusCode);
        var finalImage = Assert.Single(repository.Images[id]);
        Assert.Equal(40, finalImage.FocusX);
        Assert.Equal(15, finalImage.FocusY);
    }

    [Fact]
    public async Task Get_all_passes_the_viewer_role_and_treats_invalid_keys_as_visitors()
    {
        var repository = new FakeAnimalRepository
        {
            AllResult = [new Animal { Id = 1, CommonName = "Visible", Status = AnimalStatus.Approved }]
        };
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        (string? Key, Role? Role)[] callers =
        [
            (null, null),
            ("stale-key", null),
            (ApiFactory.TesterKey, Role.Tester),
            (ApiFactory.TestKey, Role.Admin)
        ];

        foreach (var caller in callers)
        {
            using var request = CreateRequest(HttpMethod.Get, "/api/animals", caller.Key);
            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(caller.Role, repository.GetAllViewers.Last());
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("Visible", Assert.Single(document.RootElement.EnumerateArray())
                .GetProperty("commonName").GetString());
        }
    }

    [Fact]
    public async Task Animal_list_pages_are_stable_bounded_and_validate_pagination()
    {
        var repository = new FakeAnimalRepository
        {
            AllResult =
            [
                new Animal { Id = 3, CommonName = "C", Status = AnimalStatus.Approved },
                new Animal { Id = 1, CommonName = "A", Status = AnimalStatus.Approved },
                new Animal { Id = 2, CommonName = "B", Status = AnimalStatus.Approved }
            ]
        };
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var response = await client.GetAsync("/api/animals?page=2&pageSize=2");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var envelope = document.RootElement;
        var animal = Assert.Single(envelope.GetProperty("items").EnumerateArray());

        Assert.Equal("C", animal.GetProperty("commonName").GetString());
        Assert.Equal(2, envelope.GetProperty("page").GetInt32());
        Assert.Equal(2, envelope.GetProperty("pageSize").GetInt32());
        Assert.Equal(3, envelope.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, envelope.GetProperty("totalPages").GetInt32());
        Assert.Equal((2, 2), Assert.Single(repository.PageCalls));

        foreach (var invalidQuery in new[] { "?page=0", "?pageSize=0", "?pageSize=101", "?page=invalid" })
        {
            using var invalid = await client.GetAsync("/api/animals" + invalidQuery);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        Assert.Single(repository.PageCalls);
    }

    [Fact]
    public async Task Animal_list_without_paging_values_returns_every_animal_as_an_array()
    {
        const int animalCount = Pagination.MaxPageSize + 5;
        var repository = new FakeAnimalRepository
        {
            AllResult = Enumerable.Range(1, animalCount)
                .Select(id => new Animal { Id = id, CommonName = "Animal " + id, Status = AnimalStatus.Approved })
                .ToList()
        };
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var response = await client.GetAsync("/api/animals");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Array, document.RootElement.ValueKind);
        Assert.Equal(animalCount, document.RootElement.GetArrayLength());
        Assert.Empty(repository.PageCalls);
    }

    [Theory]
    [InlineData("?page=2", 2, Pagination.DefaultPageSize)]
    [InlineData("?pageSize=2", Pagination.DefaultPage, 2)]
    public async Task Animal_list_with_one_paging_value_uses_the_default_for_the_other(string query, int page,
        int pageSize)
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var response = await client.GetAsync("/api/animals" + query);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(page, document.RootElement.GetProperty("page").GetInt32());
        Assert.Equal(pageSize, document.RootElement.GetProperty("pageSize").GetInt32());
        Assert.Equal((page, pageSize), Assert.Single(repository.PageCalls));
    }

    [Fact]
    public async Task Animal_list_accepts_the_maximum_page_size()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var response = await client.GetAsync("/api/animals?pageSize=" + Pagination.MaxPageSize);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Pagination.MaxPageSize, document.RootElement.GetProperty("pageSize").GetInt32());
        Assert.Equal((Pagination.DefaultPage, Pagination.MaxPageSize), Assert.Single(repository.PageCalls));
    }

    [Fact]
    public async Task Paged_animal_list_hides_pending_animals_from_visitors_and_passes_the_viewer()
    {
        var repository = new FakeAnimalRepository
        {
            AllResult =
            [
                new Animal { Id = 1, CommonName = "Visible", Status = AnimalStatus.Approved },
                new Animal { Id = 2, CommonName = "Hidden", Status = AnimalStatus.Pending }
            ]
        };
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var anonymous = await client.GetAsync("/api/animals?page=1&pageSize=10");
        using var anonymousDocument = JsonDocument.Parse(await anonymous.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, anonymous.StatusCode);
        Assert.Equal("Visible", Assert.Single(anonymousDocument.RootElement.GetProperty("items").EnumerateArray())
            .GetProperty("commonName").GetString());
        Assert.Equal(1, anonymousDocument.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Null(repository.GetAllViewers.Last());

        using var testerRequest = CreateRequest(HttpMethod.Get, "/api/animals?page=1&pageSize=10",
            ApiFactory.TesterKey);
        using var tester = await client.SendAsync(testerRequest);
        using var testerDocument = JsonDocument.Parse(await tester.Content.ReadAsStringAsync());
        Assert.Equal(["Hidden", "Visible"], testerDocument.RootElement.GetProperty("items").EnumerateArray()
            .Select(animal => animal.GetProperty("commonName").GetString()).Order());
        Assert.Equal(Role.Tester, repository.GetAllViewers.Last());
    }

    [Fact]
    public async Task Pending_animal_review_list_without_paging_values_returns_an_array()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Pending);
        repository.AddAnimal(2, AnimalStatus.Pending);
        repository.AddAnimal(3, AnimalStatus.Approved);
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Get, "/api/admin/review/animals", ApiFactory.TestKey);

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([1, 2], document.RootElement.EnumerateArray()
            .Select(animal => animal.GetProperty("id").GetInt32()).Order());
    }

    [Fact]
    public async Task Pending_animal_review_list_returns_a_paged_envelope()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Pending);
        repository.AddAnimal(2, AnimalStatus.Pending);
        repository.AddAnimal(3, AnimalStatus.Approved);
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Get, "/api/admin/review/animals?page=2&pageSize=1",
            ApiFactory.TestKey);

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var envelope = document.RootElement;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, Assert.Single(envelope.GetProperty("items").EnumerateArray())
            .GetProperty("id").GetInt32());
        Assert.Equal(2, envelope.GetProperty("page").GetInt32());
        Assert.Equal(1, envelope.GetProperty("pageSize").GetInt32());
        Assert.Equal(2, envelope.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, envelope.GetProperty("totalPages").GetInt32());
    }

    [Fact]
    public async Task Pending_animal_review_list_validates_pagination()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Pending);
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        foreach (var invalidQuery in new[] { "?page=0", "?pageSize=0", "?pageSize=101", "?page=invalid" })
        {
            using var request = CreateRequest(HttpMethod.Get, "/api/admin/review/animals" + invalidQuery,
                ApiFactory.TestKey);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task Animal_reads_return_source_English_text_fields()
    {
        var animal = new Animal
        {
            Id = 1,
            CommonName = "Okapi",
            Habitat = "Dense rainforest",
            RangeRegion = "Central Africa",
            Profile = "A forest giraffe.",
            Status = AnimalStatus.Approved
        };
        var repository = new FakeAnimalRepository
        {
            AllResult = [animal]
        };
        repository.Animals.Add(animal.Id, animal);
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var listResponse = await client.GetAsync("/api/animals");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var listBody = await listResponse.Content.ReadAsStringAsync();
        using var listDocument = JsonDocument.Parse(listBody);
        AssertEnglishTextFields(Assert.Single(listDocument.RootElement.EnumerateArray()));

        using var localizedListResponse = await client.GetAsync("/api/animals?lang=de");
        Assert.Equal(HttpStatusCode.OK, localizedListResponse.StatusCode);
        Assert.Equal(listBody, await localizedListResponse.Content.ReadAsStringAsync());

        using var detailResponse = await client.GetAsync("/api/animals/1");
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var detailBody = await detailResponse.Content.ReadAsStringAsync();
        using var detailDocument = JsonDocument.Parse(detailBody);
        AssertEnglishTextFields(detailDocument.RootElement);

        using var localizedDetailResponse = await client.GetAsync("/api/animals/1?lang=fr");
        Assert.Equal(HttpStatusCode.OK, localizedDetailResponse.StatusCode);
        Assert.Equal(detailBody, await localizedDetailResponse.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Former_routes_return_not_found()
    {
        using var host = new TestHost(new FakeAnimalRepository());
        var client = host.CreateClient();
        (HttpMethod Method, string Path)[] routes =
        [
            (HttpMethod.Post, "/api/" + "trans" + "late"),
            (HttpMethod.Put, "/api/animals/1/" + "trans" + "lations/de"),
            (HttpMethod.Post, "/api/animals/1/" + "trans" + "late-missing"),
            (HttpMethod.Get, "/api/admin/missing-" + "trans" + "lations")
        ];

        foreach (var route in routes)
        {
            using var request = CreateRequest(route.Method, route.Path, ApiFactory.TestKey,
                route.Method == HttpMethod.Get ? null : JsonContent.Create(new { }));
            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task Pending_and_rejected_animals_are_visible_only_to_the_correct_callers_on_all_public_reads()
    {
        (string? Key, Role? Role)[] callers =
        [
            (null, null),
            ("stale-key", null),
            (ApiFactory.TesterKey, Role.Tester),
            (ApiFactory.TestKey, Role.Admin)
        ];
        string[] paths =
        [
            "/api/animals/1",
            "/api/animals/1/images"
        ];

        foreach (var status in new[] { AnimalStatus.Pending, AnimalStatus.Rejected })
        {
            var repository = new FakeAnimalRepository();
            repository.AddAnimal(1, status);
            using var host = new TestHost(repository);
            var client = host.CreateClient();

            foreach (var caller in callers)
            {
                var expected = status == AnimalStatus.Pending
                    ? caller.Role is null ? HttpStatusCode.NotFound : HttpStatusCode.OK
                    : caller.Role == Role.Admin ? HttpStatusCode.OK : HttpStatusCode.NotFound;

                foreach (var path in paths)
                {
                    using var request = CreateRequest(HttpMethod.Get, path, caller.Key);
                    using var response = await client.SendAsync(request);
                    Assert.Equal(expected, response.StatusCode);
                    Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
                }
            }
        }
    }

    [Fact]
    public async Task Admin_create_is_approved()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Admin animal", IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Forest", HabitatTypes = ["forest"],
                RangeRegion = "Africa", RangeAreas = ["africa"]
            }));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal([Role.Admin], repository.CreateRoles);
        Assert.Equal(AnimalStatus.Approved, repository.Animals.Single().Value.Status);
    }

    [Fact]
    public async Task Tester_create_is_pending()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var request = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TesterKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Tester animal", IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Forest", HabitatTypes = ["forest"], RangeRegion = "Africa"
            }));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal([Role.Tester], repository.CreateRoles);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(AnimalStatus.Pending, document.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Tester_cannot_update_approved_animals_but_can_update_pending_animals()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Approved);
        repository.AddAnimal(2, AnimalStatus.Pending, "tester");
        using var host = new TestHost(repository);
        var client = host.CreateClient();
        using var forbiddenRequest = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TesterKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Updated", IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Forest", HabitatTypes = ["forest"], RangeRegion = "Africa"
            }));
        using var forbidden = await client.SendAsync(forbiddenRequest);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal([Role.Tester], repository.UpdateRoles);
        Assert.Empty(repository.UpdatedIds);

        using var pendingRequest = CreateRequest(HttpMethod.Put, "/api/animals/2", ApiFactory.TesterKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Updated", IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Forest", HabitatTypes = ["forest"], RangeRegion = "Africa"
            }));
        using var pending = await client.SendAsync(pendingRequest);
        Assert.Equal(HttpStatusCode.OK, pending.StatusCode);
        Assert.Equal([2], repository.UpdatedIds);

        using var unknownRequest = CreateRequest(HttpMethod.Put, "/api/animals/99", ApiFactory.TesterKey,
            JsonContent.Create(new CreateAnimalRequest
            {
                CommonName = "Updated", IucnStatus = IucnStatusCatalog.LeastConcern,
                Habitat = "Forest", HabitatTypes = ["forest"], RangeRegion = "Africa"
            }));
        using var unknown = await client.SendAsync(unknownRequest);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Admin_can_update_any_status()
    {
        foreach (var status in new[] { AnimalStatus.Approved, AnimalStatus.Pending, AnimalStatus.Rejected })
        {
            var repository = new FakeAnimalRepository();
            repository.AddAnimal(1, status);
            using var host = new TestHost(repository);
            var client = host.CreateClient();
            using var request = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
                JsonContent.Create(new CreateAnimalRequest
                {
                    CommonName = "Updated", IucnStatus = IucnStatusCatalog.LeastConcern,
                    Habitat = "Forest", HabitatTypes = ["forest"],
                    RangeRegion = "Africa", RangeAreas = []
                }));

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal([1], repository.UpdatedIds);
            Assert.Equal([Role.Admin], repository.UpdateRoles);
        }
    }

    [Fact]
    public async Task Admin_can_delete_every_status_and_tester_can_delete_only_their_pending_animal()
    {
        foreach (var status in new[] { AnimalStatus.Approved, AnimalStatus.Pending, AnimalStatus.Rejected })
        {
            var repository = new FakeAnimalRepository();
            repository.AddAnimal(1, status);
            using var host = new TestHost(repository);
            var client = host.CreateClient();
            using var request = CreateRequest(HttpMethod.Delete, "/api/animals/1", ApiFactory.TestKey);

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Equal([false], repository.DeleteTesterOnlyFlags);
        }

        var testerRepository = new FakeAnimalRepository();
        testerRepository.AddAnimal(1, AnimalStatus.Pending, "tester");
        using (var host = new TestHost(testerRepository))
        {
            var client = host.CreateClient();
            using var request = CreateRequest(HttpMethod.Delete, "/api/animals/1", ApiFactory.TesterKey);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Equal([true], testerRepository.DeleteTesterOnlyFlags);
        }

        foreach (var status in new[] { AnimalStatus.Approved, AnimalStatus.Rejected })
        {
            var repository = new FakeAnimalRepository();
            repository.AddAnimal(1, status, "tester");
            using var host = new TestHost(repository);
            var client = host.CreateClient();
            using var request = CreateRequest(HttpMethod.Delete, "/api/animals/1", ApiFactory.TesterKey);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        var unknownRepository = new FakeAnimalRepository();
        using (var host = new TestHost(unknownRepository))
        {
            var client = host.CreateClient();
            using var request = CreateRequest(HttpMethod.Delete, "/api/animals/99", ApiFactory.TesterKey);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using (var host = new TestHost(new FakeAnimalRepository()))
        {
            var client = host.CreateClient();
            using var response = await client.DeleteAsync("/api/animals/1");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task Review_list_requires_admin_access()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Pending);
        repository.Animals[1].RangeAreas = ["africa"];
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var adminRequest = CreateRequest(HttpMethod.Get, "/api/admin/review/animals", ApiFactory.TestKey);
        using var adminResponse = await client.SendAsync(adminRequest);
        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);

        using var testerRequest = CreateRequest(HttpMethod.Get, "/api/admin/review/animals", ApiFactory.TesterKey);
        using var testerResponse = await client.SendAsync(testerRequest);
        Assert.Equal(HttpStatusCode.Forbidden, testerResponse.StatusCode);

        using var noKeyResponse = await client.GetAsync("/api/admin/review/animals");
        Assert.Equal(HttpStatusCode.Unauthorized, noKeyResponse.StatusCode);
    }

    [Fact]
    public async Task Approve_changes_status_only_for_pending_animals()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Pending);
        repository.Animals[1].RangeAreas = ["africa"];
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var approveRequest = CreateRequest(HttpMethod.Post, "/api/admin/review/animals/1/approve",
            ApiFactory.TestKey);
        using var approved = await client.SendAsync(approveRequest);

        Assert.Equal(HttpStatusCode.NoContent, approved.StatusCode);
        Assert.Equal(AnimalStatus.Approved, repository.Animals[1].Status);

        using var conflictRequest = CreateRequest(HttpMethod.Post, "/api/admin/review/animals/1/approve",
            ApiFactory.TestKey);
        using var conflict = await client.SendAsync(conflictRequest);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        using var missingRequest = CreateRequest(HttpMethod.Post, "/api/admin/review/animals/99/approve",
            ApiFactory.TestKey);
        using var missing = await client.SendAsync(missingRequest);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Reject_accepts_an_empty_body_trims_notes_and_validates_length()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Pending);
        repository.AddAnimal(2, AnimalStatus.Pending);
        repository.AddAnimal(3, AnimalStatus.Pending);
        repository.AddAnimal(4, AnimalStatus.Approved);
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var emptyBodyRequest = CreateRequest(HttpMethod.Post, "/api/admin/review/animals/1/reject",
            ApiFactory.TestKey);
        using var emptyBody = await client.SendAsync(emptyBodyRequest);
        Assert.Equal(HttpStatusCode.NoContent, emptyBody.StatusCode);
        Assert.Equal(AnimalStatus.Rejected, repository.Animals[1].Status);
        Assert.Null(repository.RejectionNotes[0]);

        using var noteRequest = CreateRequest(HttpMethod.Post, "/api/admin/review/animals/2/reject",
            ApiFactory.TestKey, JsonContent.Create(new RejectAnimalRequest { Note = "  needs review  " }));
        using var noteResponse = await client.SendAsync(noteRequest);
        Assert.Equal(HttpStatusCode.NoContent, noteResponse.StatusCode);
        Assert.Equal("needs review", repository.RejectionNotes[1]);

        using var longNoteRequest = CreateRequest(HttpMethod.Post, "/api/admin/review/animals/3/reject",
            ApiFactory.TestKey, JsonContent.Create(new RejectAnimalRequest { Note = new string('n', 501) }));
        using var longNoteResponse = await client.SendAsync(longNoteRequest);
        Assert.Equal(HttpStatusCode.BadRequest, longNoteResponse.StatusCode);
        Assert.Equal(2, repository.RejectionNotes.Count);

        using var conflictRequest = CreateRequest(HttpMethod.Post, "/api/admin/review/animals/4/reject",
            ApiFactory.TestKey);
        using var conflict = await client.SendAsync(conflictRequest);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task Review_post_routes_return_unauthorized_without_a_key()
    {
        using var host = new TestHost(new FakeAnimalRepository());
        var client = host.CreateClient();

        using var approve = await client.PostAsync("/api/admin/review/animals/1/approve", null);
        using var reject = await client.PostAsync("/api/admin/review/animals/1/reject", null);

        Assert.Equal(HttpStatusCode.Unauthorized, approve.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, reject.StatusCode);
    }

    [Fact]
    public async Task Search_logging_returns_not_found_when_the_repository_rejects_a_pending_animal()
    {
        using var host = new TestHost(new FakeAnimalRepository(), searchRepository: new FakeSearchRepository(false));
        var client = host.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/searches", new CreateSearchRequest
        {
            QueryText = "pending animal",
            AnimalId = 12
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, string path, string? key,
        HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        if (key is not null)
        {
            request.Headers.Add(AdminKey.HeaderName, key);
        }

        return request;
    }

    private static HttpContent FactSourceAnimalRequest(IEnumerable<AnimalFactSource>? factSources,
        decimal? lengthMax, bool includeFactSources = true, bool includeRangeValue = true,
        string? rangeRegion = "Africa", string? rangeKind = null, string[]? rangeAreas = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["commonName"] = "Fact source animal",
            ["scientificName"] = "Panthera leo",
            ["iucnStatus"] = IucnStatusCatalog.LeastConcern,
            ["habitat"] = "Forest",
            ["habitatTypes"] = new[] { "forest" },
            ["rangeRegion"] = includeRangeValue ? rangeRegion : null,
            ["rangeAreas"] = includeRangeValue ? rangeAreas ?? ["africa"] : [],
            ["rangeKind"] = rangeKind,
            ["lengthMmMin"] = null,
            ["lengthMmMax"] = lengthMax
        };
        if (includeFactSources)
        {
            body["factSources"] = factSources?.ToArray();
        }

        return JsonContent.Create(body);
    }

    private static IReadOnlyList<AnimalFactSource> InvalidFactSources(string scenario)
    {
        var source = new AnimalFactSource { Fact = "length", SourceKind = "manual" };
        return scenario switch
        {
            "unknown-fact" => [new AnimalFactSource { Fact = "tail", SourceKind = "manual" }],
            "invalid-range-kind" => [new AnimalFactSource { Fact = "range", SourceKind = "eol" }],
            "invalid-range-dataset" =>
                [new AnimalFactSource { Fact = "range", SourceKind = "dataset", DatasetKey = "fishbase" }],
            "range-extraneous-dataset" =>
                [new AnimalFactSource { Fact = "range", SourceKind = "gbif", DatasetKey = "mdd" }],
            "range-empty-value" => [new AnimalFactSource { Fact = "range", SourceKind = "iucn" }],
            "unknown-kind" => [new AnimalFactSource { Fact = "length", SourceKind = "unknown" }],
            "duplicate-fact" => [source, new AnimalFactSource { Fact = "length", SourceKind = "wikipedia" }],
            "missing-dataset" => [new AnimalFactSource { Fact = "length", SourceKind = "dataset" }],
            "unknown-dataset" =>
                [new AnimalFactSource { Fact = "length", SourceKind = "dataset", DatasetKey = "missing" }],
            "long-dataset" =>
                [new AnimalFactSource { Fact = "length", SourceKind = "dataset", DatasetKey = new string('x', 21) }],
            "extraneous-dataset" =>
                [new AnimalFactSource { Fact = "length", SourceKind = "manual", DatasetKey = "combine" }],
            "long-label" =>
                [new AnimalFactSource { Fact = "length", SourceKind = "manual", Label = new string('x', 201) }],
            "long-detail" =>
                [new AnimalFactSource { Fact = "length", SourceKind = "manual", Detail = new string('x', 101) }],
            "invalid-url" =>
                [new AnimalFactSource { Fact = "length", SourceKind = "manual", SourceUrl = "ftp://example.test" }],
            "malformed-url" =>
                [new AnimalFactSource { Fact = "length", SourceKind = "manual", SourceUrl = "http:example.test" }],
            "long-url" =>
                [new AnimalFactSource { Fact = "length", SourceKind = "manual", SourceUrl = "https://example.test/" + new string('x', 500) }],
            "empty-value" => [new AnimalFactSource { Fact = "weight", SourceKind = "manual" }],
            "null-source" => [null!],
            _ => throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown fact source test case.")
        };
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AnimalDatabase.Api.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not find AnimalDatabase.Api.sln above the test output directory.");
    }

    private static HttpContent ValidAnimalRequest(string commonName, string? scientificName) =>
        JsonContent.Create(new
        {
            commonName,
            scientificName,
            iucnStatus = IucnStatusCatalog.LeastConcern,
            habitatTypes = new[] { "forest" },
            rangeRegion = "Africa",
            rangeAreas = new[] { "africa" }
        });

    private static async Task<string> ReadResponseString(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return body.StartsWith('"') ? JsonSerializer.Deserialize<string>(body)! : body;
    }

    private static HttpContent AnimalRequestContent(string? iucnStatus, bool omitIucnStatus)
    {
        var body = new Dictionary<string, object?>
        {
            ["commonName"] = "Test animal",
            ["habitat"] = "Forest",
            ["habitatTypes"] = new[] { "forest" },
            ["rangeRegion"] = "Africa",
            ["rangeAreas"] = new[] { "africa" }
        };
        if (!omitIucnStatus)
        {
            body["iucnStatus"] = iucnStatus;
        }

        return JsonContent.Create(body);
    }

    private static void AssertCanonicalMeasurements(JsonElement animal, decimal lengthMin, decimal lengthMax,
        decimal wingspanMin, decimal wingspanMax, decimal legSpanMin, decimal legSpanMax, decimal heightMin,
        decimal heightMax, decimal weightMin, decimal weightMax, decimal lifespanMin, decimal lifespanMax)
    {
        Assert.Equal(lengthMin, animal.GetProperty("lengthMmMin").GetDecimal());
        Assert.Equal(lengthMax, animal.GetProperty("lengthMmMax").GetDecimal());
        Assert.Equal(wingspanMin, animal.GetProperty("wingspanMmMin").GetDecimal());
        Assert.Equal(wingspanMax, animal.GetProperty("wingspanMmMax").GetDecimal());
        Assert.Equal(legSpanMin, animal.GetProperty("legSpanMmMin").GetDecimal());
        Assert.Equal(legSpanMax, animal.GetProperty("legSpanMmMax").GetDecimal());
        Assert.Equal(heightMin, animal.GetProperty("heightMmMin").GetDecimal());
        Assert.Equal(heightMax, animal.GetProperty("heightMmMax").GetDecimal());
        Assert.Equal(weightMin, animal.GetProperty("weightGramsMin").GetDecimal());
        Assert.Equal(weightMax, animal.GetProperty("weightGramsMax").GetDecimal());
        Assert.Equal(lifespanMin, animal.GetProperty("lifespanMonthsMin").GetDecimal());
        Assert.Equal(lifespanMax, animal.GetProperty("lifespanMonthsMax").GetDecimal());
    }

    private static void AssertLegSpan(JsonElement animal, decimal? min, decimal? max)
    {
        var minimum = animal.GetProperty("legSpanMmMin");
        var maximum = animal.GetProperty("legSpanMmMax");
        Assert.Equal(min is null ? JsonValueKind.Null : JsonValueKind.Number, minimum.ValueKind);
        Assert.Equal(max is null ? JsonValueKind.Null : JsonValueKind.Number, maximum.ValueKind);
        if (min is not null)
        {
            Assert.Equal(min.Value, minimum.GetDecimal());
        }

        if (max is not null)
        {
            Assert.Equal(max.Value, maximum.GetDecimal());
        }
    }

    private static void AssertEnglishTextFields(JsonElement animal)
    {
        Assert.Equal("Okapi", animal.GetProperty("commonName").GetString());
        Assert.Equal("Dense rainforest", animal.GetProperty("habitat").GetString());
        Assert.Equal("Central Africa", animal.GetProperty("rangeRegion").GetString());
        Assert.Equal("A forest giraffe.", animal.GetProperty("profile").GetString());
    }

    private sealed class TestHost : IDisposable
    {
        private readonly ApiFactory _parent;
        private readonly WebApplicationFactory<Program> _factory;

        public TestHost(FakeAnimalRepository repository, ISearchRepository? searchRepository = null,
            IMediaQueue? mediaQueue = null, IImageCreditLookup? imageCreditLookup = null,
            IIucnRefreshQueue? iucnRefreshQueue = null, IIucnStatusService? iucnStatusService = null,
            FakeTraitDatasetStore? traitDatasetStore = null)
        {
            _parent = new ApiFactory();
            _factory = _parent.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IAnimalRepository>(repository);
                services.AddSingleton<ITraitDatasetStore>(traitDatasetStore ?? new FakeTraitDatasetStore());
                if (searchRepository is not null)
                {
                    services.AddSingleton(searchRepository);
                }

                if (mediaQueue is not null)
                {
                    services.AddSingleton(mediaQueue);
                }

                if (imageCreditLookup is not null)
                {
                    services.AddSingleton(imageCreditLookup);
                }

                if (iucnRefreshQueue is not null)
                {
                    services.AddSingleton(iucnRefreshQueue);
                }

                if (iucnStatusService is not null)
                {
                    services.AddSingleton(iucnStatusService);
                }
            }));
        }

        public HttpClient CreateClient() => _factory.CreateClient();

        public void Dispose()
        {
            _factory.Dispose();
            _parent.Dispose();
        }
    }

    private sealed class FakeMediaQueue : IMediaQueue
    {
        public int Notifications { get; private set; }

        public void Notify() => Notifications++;
    }

    private sealed class FakeIucnRefreshQueue : IIucnRefreshQueue
    {
        public List<int> AnimalIds { get; } = [];

        public void Enqueue(int animalId) => AnimalIds.Add(animalId);
    }

    private static string CommonsImageInfo(string? licenseName, string? licenseUrl) =>
        $$"""
        {
          "query": {
            "pages": [{
              "imageinfo": [{
                "descriptionurl": "https://commons.wikimedia.org/wiki/File:Okapi.jpg",
                "extmetadata": {
                  "Artist": { "value": "Photographer" },
                  "LicenseShortName": { "value": "{{licenseName}}" },
                  "LicenseUrl": { "value": "{{licenseUrl}}" }
                }
              }]
            }]
          }
        }
        """;

    [Fact]
    public async Task Admin_create_and_update_enforce_legacy_Oceania_compatibility()
    {
        var repository = new FakeAnimalRepository();
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var createNewAreas = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            FactSourceAnimalRequest(null, null, rangeAreas: ["asia", "southeast asia"]));
        using var created = await client.SendAsync(createNewAreas);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(["asia", "southeast asia"], repository.CreateRequests.Single().RangeAreas);

        using var createLegacy = CreateRequest(HttpMethod.Post, "/api/animals", ApiFactory.TestKey,
            FactSourceAnimalRequest(null, null, rangeAreas: ["oceania"]));
        using var rejectedCreate = await client.SendAsync(createLegacy);
        Assert.Equal(HttpStatusCode.BadRequest, rejectedCreate.StatusCode);
        Assert.Single(repository.CreateRequests);

        repository.AddAnimal(1, AnimalStatus.Approved);
        var legacyAnimal = repository.Animals[1];
        legacyAnimal.ScientificName = "Panthera leo";
        legacyAnimal.RangeAreas = ["oceania"];
        legacyAnimal.RangeRegion = "New Zealand";
        legacyAnimal.RangeKind = RangeKindCatalog.FoundIn;
        using var keepLegacy = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            FactSourceAnimalRequest(null, null, rangeAreas: ["oceania"]));
        using var kept = await client.SendAsync(keepLegacy);
        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        Assert.Equal(["oceania"], repository.UpdateRequests.Last().RangeAreas);

        using var replaceLegacy = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            FactSourceAnimalRequest(null, null, rangeAreas: ["new zealand", "australia"]));
        using var replaced = await client.SendAsync(replaceLegacy);
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        Assert.Equal(["new zealand", "australia"], legacyAnimal.RangeAreas);

        using var restoreLegacy = CreateRequest(HttpMethod.Put, "/api/animals/1", ApiFactory.TestKey,
            FactSourceAnimalRequest(null, null, rangeAreas: ["oceania"]));
        using var rejectedRestore = await client.SendAsync(restoreLegacy);
        Assert.Equal(HttpStatusCode.BadRequest, rejectedRestore.StatusCode);

        repository.AddAnimal(2, AnimalStatus.Approved);
        repository.Animals[2].ScientificName = "Panthera leo";
        repository.Animals[2].RangeAreas = ["asia"];
        using var addSoutheastAsia = CreateRequest(HttpMethod.Put, "/api/animals/2", ApiFactory.TestKey,
            FactSourceAnimalRequest(null, null, rangeAreas: ["asia", "southeast asia"]));
        using var updatedAsia = await client.SendAsync(addSoutheastAsia);
        Assert.Equal(HttpStatusCode.OK, updatedAsia.StatusCode);
        Assert.Equal(["asia", "southeast asia"], repository.Animals[2].RangeAreas);
    }

    [Fact]
    public async Task Admin_range_area_review_returns_sorted_lists_and_requires_the_admin_role()
    {
        var repository = new FakeAnimalRepository();
        repository.AddAnimal(1, AnimalStatus.Approved);
        repository.Animals[1].CommonName = "Kiwi";
        repository.Animals[1].RangeAreas = ["oceania"];
        repository.AddAnimal(2, AnimalStatus.Rejected);
        repository.Animals[2].CommonName = "Emu";
        repository.Animals[2].RangeAreas = ["oceania", "pacific ocean"];
        repository.AddAnimal(3, AnimalStatus.Rejected);
        repository.Animals[3].CommonName = "Himalaya pika";
        repository.Animals[3].RangeAreas = ["asia"];
        repository.Animals[3].RangeRegion = "Himalayas";
        repository.AddAnimal(4, AnimalStatus.Pending);
        repository.Animals[4].CommonName = "Borneo bat";
        repository.Animals[4].ScientificName = "Pteropus borneoensis";
        repository.Animals[4].RangeAreas = ["asia"];
        repository.Animals[4].RangeRegion = "South-East Asia; Malay Peninsula";
        repository.Animals[4].RangeKind = RangeKindCatalog.EndemicTo;
        repository.AddAnimal(5, AnimalStatus.Pending);
        repository.Animals[5].CommonName = "Sunda pangolin";
        repository.Animals[5].RangeAreas = ["asia", "southeast asia"];
        repository.AllResult = repository.Animals.Values.ToArray();
        using var host = new TestHost(repository);
        var client = host.CreateClient();

        using var anonymous = await client.GetAsync("/api/admin/range-areas");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var testerRequest = CreateRequest(HttpMethod.Get, "/api/admin/range-areas", ApiFactory.TesterKey);
        using var tester = await client.SendAsync(testerRequest);
        Assert.Equal(HttpStatusCode.Forbidden, tester.StatusCode);

        using var adminRequest = CreateRequest(HttpMethod.Get, "/api/admin/range-areas", ApiFactory.TestKey);
        using var response = await client.SendAsync(adminRequest);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var legacy = root.GetProperty("legacyOceania").EnumerateArray().ToArray();
        var asia = root.GetProperty("asiaReview").EnumerateArray().ToArray();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(Role.Admin, repository.GetAllViewers.Last());
        Assert.Equal(["Emu", "Kiwi"], legacy.Select(item => item.GetProperty("commonName").GetString()));
        Assert.Equal([AnimalStatus.Rejected, AnimalStatus.Approved],
            legacy.Select(item => item.GetProperty("status").GetString()));
        Assert.DoesNotContain(legacy, item => item.TryGetProperty("mentionsSoutheastAsia", out _));
        Assert.Equal(["Borneo bat", "Himalaya pika"], asia.Select(item => item.GetProperty("commonName").GetString()));
        Assert.True(asia[0].GetProperty("mentionsSoutheastAsia").GetBoolean());
        Assert.False(asia[1].GetProperty("mentionsSoutheastAsia").GetBoolean());
        Assert.Equal("South-East Asia; Malay Peninsula", asia[0].GetProperty("endemicTo").GetString());
        Assert.Equal(["asia"], asia[0].GetProperty("rangeAreas").EnumerateArray()
            .Select(area => area.GetString()));
    }

    private static CreateAnimalRequest CreateAnimalRequestWithImages(params string[] urls) => new()
    {
        CommonName = "Duplicate photo test animal",
        IucnStatus = IucnStatusCatalog.LeastConcern,
        Habitat = "Forest",
        HabitatTypes = ["forest"],
        RangeRegion = "Africa",
        RangeAreas = ["africa"],
        Images = urls.Select(url => new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = url,
            FocusX = 50,
            FocusY = 50
        }).ToList()
    };

    private sealed class FakeAnimalRepository : IAnimalRepository
    {
        private int _nextId = 100;
        private int _nextImageId = 1;

        public Dictionary<int, Animal> Animals { get; } = [];
        public Dictionary<int, List<AnimalImage>> Images { get; } = [];
        public IReadOnlyList<Animal> AllResult { get; set; } = [];
        public List<Role?> GetAllViewers { get; } = [];
        public List<(int Page, int PageSize)> PageCalls { get; } = [];
        public List<Role?> GetByIdViewers { get; } = [];
        public List<Role?> ImageViewers { get; } = [];
        public List<Role> CreateRoles { get; } = [];
        public List<Role> UpdateRoles { get; } = [];
        public List<int> UpdatedIds { get; } = [];
        public bool RemoveImageBeforeNextUpdate { get; set; }
        public List<CreateAnimalRequest> CreateRequests { get; } = [];
        public List<CreateAnimalRequest> UpdateRequests { get; } = [];
        public List<bool> DeleteTesterOnlyFlags { get; } = [];
        public List<string?> RejectionNotes { get; } = [];

        public void AddAnimal(int id, string status, string submittedBy = "admin")
        {
            Animals[id] = new Animal
            {
                Id = id,
                CommonName = "Animal " + id,
                Status = status,
                SubmittedBy = submittedBy
            };
        }

        public Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer, CancellationToken cancellationToken = default)
        {
            GetAllViewers.Add(viewer);
            foreach (var animal in AllResult)
            {
                SetThumbnailFocus(animal);
            }

            return Task.FromResult(AllResult);
        }

        public Task<PagedResult<Animal>> GetPageAsync(Role? viewer, int page, int pageSize,
            CancellationToken cancellationToken = default)
        {
            PageCalls.Add((page, pageSize));
            GetAllViewers.Add(viewer);
            var visible = AllResult.Where(animal => AnimalVisibility.StatusesFor(viewer).Contains(animal.Status))
                .OrderBy(animal => animal.CommonName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(animal => animal.Id)
                .ToList();
            var items = visible.Skip((int)Math.Min(int.MaxValue, (long)(page - 1) * pageSize)).Take(pageSize).ToList();
            foreach (var animal in items)
            {
                SetThumbnailFocus(animal);
            }

            return Task.FromResult(PagedResult<Animal>.Create(items, page, pageSize, visible.Count));
        }

        public Task<Animal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken = default)
        {
            GetByIdViewers.Add(viewer);
            var animal = FindVisible(id, viewer);
            if (animal is not null)
            {
                SetThumbnailFocus(animal);
            }

            return Task.FromResult(animal);
        }

        public Task<IReadOnlyList<string>> GetEndemicPlacesAsync(CancellationToken cancellationToken = default)
        {
            IReadOnlyList<string> places = Animals.Values
                .Where(animal => animal.RangeKind == RangeKindCatalog.EndemicTo
                                 && AnimalVisibility.StatusesFor(Role.Admin).Contains(animal.Status)
                                 && !string.IsNullOrWhiteSpace(animal.RangeRegion))
                .Select(animal => animal.RangeRegion!)
                .ToArray();
            places = EndemicRangeNormalizer.NormalizeDistinctPlaces(places).ToArray();
            return Task.FromResult(places);
        }

        public Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult(FindVisible(id, viewer) is not null);

        public Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer,
            CancellationToken cancellationToken = default)
        {
            ImageViewers.Add(viewer);
            IReadOnlyList<AnimalImage> images = FindVisible(animalId, viewer) is null
                ? Array.Empty<AnimalImage>()
                : Images.GetValueOrDefault(animalId) ?? [];
            return Task.FromResult(images);
        }

        public Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<string> urls = Images.TryGetValue(animalId, out var images)
                ? images.OrderBy(image => image.SortOrder).Select(image => image.Url).ToArray()
                : Array.Empty<string>();
            return Task.FromResult(urls);
        }

        public Task<IReadOnlyDictionary<string, UsedOnAnimal>> FindUsedImagesAsync(IReadOnlySet<string> identityKeys,
            Role? viewer, int? excludedAnimalId = null, CancellationToken cancellationToken = default)
        {
            var visibleStatuses = AnimalVisibility.StatusesFor(viewer);
            var result = new Dictionary<string, UsedOnAnimal>(StringComparer.Ordinal);
            foreach (var (animalId, images) in Images.OrderBy(pair => pair.Key))
            {
                if (animalId == excludedAnimalId || !Animals.TryGetValue(animalId, out var animal)
                    || !visibleStatuses.Contains(animal.Status))
                {
                    continue;
                }

                foreach (var image in images)
                {
                    foreach (var key in AnimalImageIdentity.Keys(image.Url, image.OpenverseId))
                    {
                        if (identityKeys.Contains(key))
                        {
                            result.TryAdd(key, new UsedOnAnimal(animal.Id, animal.CommonName));
                        }
                    }
                }
            }

            return Task.FromResult<IReadOnlyDictionary<string, UsedOnAnimal>>(result);
        }


        public Task<AnimalCreateResult> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role submitter, CancellationToken cancellationToken = default)
        {
            CreateRequests.Add(request);
            CreateRoles.Add(submitter);
            var duplicate = ScientificNameDuplicateMatcher.Find(request.ScientificName, ScientificNameCandidates());
            if (duplicate is not null)
            {
                return Task.FromResult(new AnimalCreateResult(AnimalCreateStatus.DuplicateScientificName, null,
                    duplicate));
            }

            var id = _nextId++;
            var animal = new Animal
            {
                Id = id,
                CommonName = request.CommonName,
                ScientificName = request.ScientificName,
                IucnStatus = request.IucnStatus,
                IucnTaxonId = request.IucnTaxonId,
                HabitatTypes = request.HabitatTypes.ToList(),
                Habitat = request.Habitat,
                RangeRegion = request.RangeRegion,
                DangerLevel = request.DangerLevel,
                ActivityPattern = request.ActivityPattern,
                Skittishness = request.Skittishness,
                HandlingOk = request.HandlingOk,
                RangeKind = request.RangeKind,
                RangeAreas = request.RangeAreas.ToList(),
                UnknownFacts = request.UnknownFacts.ToList(),
                LengthMmMin = request.LengthMmMin,
                LengthMmMax = request.LengthMmMax,
                WingspanMmMin = request.WingspanMmMin,
                WingspanMmMax = request.WingspanMmMax,
                LegSpanMmMin = request.LegSpanMmMin,
                LegSpanMmMax = request.LegSpanMmMax,
                HeightMmMin = request.HeightMmMin,
                HeightMmMax = request.HeightMmMax,
                WeightGramsMin = request.WeightGramsMin,
                WeightGramsMax = request.WeightGramsMax,
                LifespanMonthsMin = request.LifespanMonthsMin,
                LifespanMonthsMax = request.LifespanMonthsMax,
                FactSources = request.FactSources?.ToList(),
                Status = submitter == Role.Admin ? AnimalStatus.Approved : AnimalStatus.Pending,
                SubmittedBy = submitter == Role.Admin ? "admin" : "tester"
            };
            Animals.Add(id, animal);
            Images[id] = CopyImages(id, images);
            SetThumbnailFocus(animal);
            return Task.FromResult(new AnimalCreateResult(AnimalCreateStatus.Created, animal));
        }

        public Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role editor, CancellationToken cancellationToken = default)
        {
            UpdateRequests.Add(request);
            UpdateRoles.Add(editor);
            if (!Animals.TryGetValue(id, out var animal))
            {
                return Task.FromResult(new AnimalWriteResult(AnimalWriteStatus.NotFound, null));
            }

            if (editor == Role.Tester && animal.Status != AnimalStatus.Pending)
            {
                return Task.FromResult(new AnimalWriteResult(AnimalWriteStatus.Forbidden, null));
            }

            var existingImages = Images.GetValueOrDefault(id) ?? [];
            if (RemoveImageBeforeNextUpdate && existingImages.Count > 0)
            {
                existingImages.RemoveAt(0);
                RemoveImageBeforeNextUpdate = false;
            }

            if (images.Any(image => image.Id != 0
                                    && !existingImages.Any(existing => existing.Id == image.Id
                                        && AnimalImageIdentity.Matches(image.Url, existing.Url))))
            {
                return Task.FromResult(new AnimalWriteResult(AnimalWriteStatus.PhotosChanged, null));
            }

            if (!string.Equals(animal.ScientificName?.Trim(), request.ScientificName?.Trim(),
                    StringComparison.OrdinalIgnoreCase))
            {
                var duplicate = ScientificNameDuplicateMatcher.Find(request.ScientificName,
                    ScientificNameCandidates(), id);
                if (duplicate is not null)
                {
                    return Task.FromResult(new AnimalWriteResult(AnimalWriteStatus.DuplicateScientificName, null,
                        duplicate));
                }
            }

            if (request.FactSources is not null)
            {
                var factSources = request.FactSources.ToList();
                var rangeSourceProvided = factSources.Any(source =>
                    source.Fact.Equals("range", StringComparison.OrdinalIgnoreCase));
                var rangeWasInvalidated = AnimalFactSourceUpdateSemantics.FindInvalidatedFacts(["range"], animal,
                    request).Contains("range", StringComparer.OrdinalIgnoreCase);
                if (!rangeSourceProvided && !rangeWasInvalidated && animal.FactSources is not null &&
                    animal.FactSources.FirstOrDefault(source =>
                        source.Fact.Equals("range", StringComparison.OrdinalIgnoreCase)) is { } existingRangeSource)
                {
                    factSources.Add(existingRangeSource);
                }

                animal.FactSources = factSources;
            }
            else if (animal.FactSources is not null)
            {
                var invalidatedFacts = AnimalFactSourceUpdateSemantics.FindInvalidatedFacts(
                    animal.FactSources.Select(source => source.Fact), animal, request)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                animal.FactSources = animal.FactSources
                    .Where(source => !invalidatedFacts.Contains(source.Fact))
                    .ToList();
            }

            animal.CommonName = request.CommonName;
            animal.ScientificName = request.ScientificName;
            animal.Habitat = request.Habitat;
            animal.RangeRegion = request.RangeRegion;
            animal.DangerLevel = request.DangerLevel;
            animal.ActivityPattern = request.ActivityPattern;
            animal.Skittishness = request.Skittishness;
            animal.HandlingOk = request.HandlingOk;
            animal.RangeKind = request.RangeKind;
            animal.RangeAreas = request.RangeAreas.ToList();
            animal.UnknownFacts = request.UnknownFacts.ToList();
            var iucnInputsChanged = animal.IucnStatus != request.IucnStatus ||
                                    animal.IucnTaxonId != request.IucnTaxonId;
            animal.IucnStatus = request.IucnStatus;
            animal.IucnTaxonId = request.IucnTaxonId;
            if (iucnInputsChanged)
            {
                animal.IucnStatusSource = null;
                animal.IucnAssessmentId = null;
                animal.IucnAssessmentYear = null;
                animal.IucnRedListVersion = null;
            }

            Images[id] = CopyImages(id, images);
            SetThumbnailFocus(animal);
            animal.HabitatTypes = request.HabitatTypes.ToList();
            animal.LengthMmMin = request.LengthMmMin;
            animal.LengthMmMax = request.LengthMmMax;
            animal.WingspanMmMin = request.WingspanMmMin;
            animal.WingspanMmMax = request.WingspanMmMax;
            animal.LegSpanMmMin = request.LegSpanMmMin;
            animal.LegSpanMmMax = request.LegSpanMmMax;
            animal.HeightMmMin = request.HeightMmMin;
            animal.HeightMmMax = request.HeightMmMax;
            animal.WeightGramsMin = request.WeightGramsMin;
            animal.WeightGramsMax = request.WeightGramsMax;
            animal.LifespanMonthsMin = request.LifespanMonthsMin;
            animal.LifespanMonthsMax = request.LifespanMonthsMax;
            UpdatedIds.Add(id);
            return Task.FromResult(new AnimalWriteResult(AnimalWriteStatus.Updated, animal));
        }

        private IEnumerable<ScientificNameDuplicate> ScientificNameCandidates() => Animals.Values
            .Select(animal => new ScientificNameDuplicate(animal.Id, animal.CommonName,
                animal.ScientificName ?? "", animal.Status));

        private List<AnimalImage> CopyImages(int animalId, IEnumerable<AnimalImage> images) =>
            images.Select((image, index) => new AnimalImage
            {
                Id = _nextImageId++,
                AnimalId = animalId,
                Kind = image.Kind,
                Url = image.Url,
                Caption = image.Caption,
                Attribution = image.Attribution,
                SourcePageUrl = image.SourcePageUrl,
                LicenseName = image.LicenseName,
                LicenseUrl = image.LicenseUrl,
                OpenverseId = image.OpenverseId,
                FocusX = image.FocusX,
                FocusY = image.FocusY,
                SortOrder = index
            }).ToList();

        private void SetThumbnailFocus(Animal animal)
        {
            var thumbnail = Images.GetValueOrDefault(animal.Id)?.OrderBy(image => image.SortOrder).FirstOrDefault();
            animal.ThumbnailFocusX = thumbnail?.FocusX;
            animal.ThumbnailFocusY = thumbnail?.FocusY;
        }


        public Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly,
            CancellationToken cancellationToken = default)
        {
            DeleteTesterOnlyFlags.Add(pendingTesterOnly);
            if (!Animals.TryGetValue(id, out var animal))
            {
                return Task.FromResult(new AnimalDeleteResult(AnimalDeleteStatus.NotFound));
            }

            if (pendingTesterOnly && (animal.Status != AnimalStatus.Pending || animal.SubmittedBy != "tester"))
            {
                return Task.FromResult(new AnimalDeleteResult(AnimalDeleteStatus.Forbidden));
            }

            Animals.Remove(id);
            return Task.FromResult(new AnimalDeleteResult(AnimalDeleteStatus.Deleted));
        }

        public Task<IReadOnlyList<Animal>> GetPendingAsync(CancellationToken cancellationToken = default)
        {
            IReadOnlyList<Animal> animals = Animals.Values.Where(animal => animal.Status == AnimalStatus.Pending).ToList();
            return Task.FromResult(animals);
        }

        public async Task<PagedResult<Animal>> GetPendingPageAsync(int page, int pageSize,
            CancellationToken cancellationToken = default)
        {
            var all = await GetPendingAsync(cancellationToken);
            var ordered = all.OrderBy(animal => animal.CreatedAt).ThenBy(animal => animal.Id).ToList();
            var items = ordered.Skip((int)Math.Min(int.MaxValue, (long)(page - 1) * pageSize)).Take(pageSize).ToList();
            return PagedResult<Animal>.Create(items, page, pageSize, ordered.Count);
        }

        public Task<AnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken = default)
        {
            if (!Animals.TryGetValue(id, out var animal))
            {
                return Task.FromResult(new AnimalReviewResult(AnimalReviewStatus.NotFound));
            }

            if (animal.Status != AnimalStatus.Pending)
            {
                return Task.FromResult(new AnimalReviewResult(AnimalReviewStatus.NotPending));
            }

            animal.Status = AnimalStatus.Approved;
            animal.ReviewedAt = DateTime.UtcNow;
            animal.ReviewNote = null;
            return Task.FromResult(new AnimalReviewResult(AnimalReviewStatus.Done));
        }

        public Task<AnimalReviewResult> RejectAsync(int id, string? note, CancellationToken cancellationToken = default)
        {
            RejectionNotes.Add(note);
            if (!Animals.TryGetValue(id, out var animal))
            {
                return Task.FromResult(new AnimalReviewResult(AnimalReviewStatus.NotFound));
            }

            if (animal.Status != AnimalStatus.Pending)
            {
                return Task.FromResult(new AnimalReviewResult(AnimalReviewStatus.NotPending));
            }

            animal.Status = AnimalStatus.Rejected;
            animal.ReviewedAt = DateTime.UtcNow;
            animal.ReviewNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            return Task.FromResult(new AnimalReviewResult(AnimalReviewStatus.Done));
        }

        private Animal? FindVisible(int id, Role? viewer)
        {
            return Animals.TryGetValue(id, out var animal) && AnimalVisibility.StatusesFor(viewer).Contains(animal.Status)
                ? animal
                : null;
        }
    }


    private sealed class FakeSearchRepository(bool result) : ISearchRepository
    {
        public Task<bool> AddAsync(CreateSearchRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(result);

        public Task<IReadOnlyList<TopSearch>> GetTopAsync(int limit, int? days,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TopSearch>>([]);
    }
}