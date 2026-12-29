using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AnimalDatabase.Api.Tests;

public class ExtinctAnimalNameMatcherTests
{
    [Fact]
    public void Exact_scientific_name_blocks_and_same_genus_only_warns()
    {
        var rows = new List<ExtinctAnimalNameRow>
        {
            new()
            {
                Id = 1, CommonName = "Tyrannosaurus rex", ScientificName = "Tyrannosaurus rex",
                Status = AnimalStatus.Approved
            },
            new()
            {
                Id = 2, CommonName = "Tarbosaurus", ScientificName = "Tarbosaurus bataar",
                Status = AnimalStatus.Approved
            }
        };

        var exact = ExtinctAnimalNameMatcher.Match(" tyrannosaurus   rex ", null, rows, AnimalVisibility.StatusesFor(Role.Admin));
        Assert.True(exact.Blocked);
        Assert.Equal(1, exact.Exact!.Id);
        Assert.Contains("id 1", exact.Message);
        Assert.Empty(exact.NearMatches);

        var genus = ExtinctAnimalNameMatcher.Match("Tyrannosaurus", null, rows, AnimalVisibility.StatusesFor(null));
        Assert.False(genus.Blocked);
        Assert.Equal(1, Assert.Single(genus.NearMatches).Id);
    }

    [Fact]
    public void Hidden_exact_match_blocks_without_showing_the_row()
    {
        var rows = new List<ExtinctAnimalNameRow>
        {
            new()
            {
                Id = 9, CommonName = "Secret", ScientificName = "Secretosaurus occultus",
                Status = AnimalStatus.Rejected
            }
        };

        var result = ExtinctAnimalNameMatcher.Match("Secretosaurus occultus", null, rows,
            AnimalVisibility.StatusesFor(Role.Tester));
        Assert.True(result.Blocked);
        Assert.Null(result.Exact);
        Assert.Equal("An extinct animal with this scientific name already exists.", result.Message);
    }

    [Fact]
    public void Editing_the_same_dinosaur_is_not_a_match()
    {
        var rows = new List<ExtinctAnimalNameRow>
        {
            new()
            {
                Id = 4, CommonName = "Stegosaurus", ScientificName = "Stegosaurus stenops",
                Status = AnimalStatus.Approved
            }
        };

        var result = ExtinctAnimalNameMatcher.Match("Stegosaurus stenops", 4, rows, AnimalVisibility.StatusesFor(null));
        Assert.False(result.Blocked);
        Assert.Empty(result.NearMatches);
    }
}

public class ExtinctAnimalWikipediaDraftMapperTests
{
    [Fact]
    public void Maps_import_fields_and_parses_only_the_lead_text()
    {
        var draft = ExtinctAnimalWikipediaDraftMapper.Map(new WikipediaImportResult
        {
            CommonName = "Tyrannosaurus rex",
            ScientificName = "Tyrannosaurus rex",
            Family = "Tyrannosauridae",
            LengthMmMax = 12400m,
            WeightGramsMax = 8400000m,
            Profile =
                "Tyrannosaurus is a genus of large theropod dinosaur from the Late Cretaceous Maastrichtian, 72.1 to 66 million years ago. It was carnivorous and bipedal. The name means \"tyrant lizard king\".",
            SourceUrl = "https://en.wikipedia.org/wiki/Tyrannosaurus",
            ImageUrl = "https://upload.wikimedia.org/wikipedia/commons/rex.jpg",
            Attribution = "Artist",
            LicenseName = "CC BY 4.0"
        });

        Assert.Equal("Tyrannosauridae", draft.Family);
        Assert.Equal(12400m, draft.LengthMmMax);
        Assert.Equal(8400000m, draft.WeightGramsMax);
        Assert.Equal("Theropoda", draft.Clade);
        Assert.Equal("Cretaceous", draft.Period);
        Assert.Equal("Late Cretaceous (Maastrichtian)", draft.PeriodStage);
        Assert.Equal(66m, draft.LivedMyaMin);
        Assert.Equal(72.1m, draft.LivedMyaMax);
        Assert.Equal("carnivore", draft.Diet);
        Assert.Equal("bipedal", draft.Locomotion);
        Assert.Equal("tyrant lizard king", draft.NameMeaning);
        Assert.Equal("https://upload.wikimedia.org/wikipedia/commons/rex.jpg", draft.Thumbnail!.Url);
        Assert.Null(draft.WingspanMmMax);
    }
}

public class PaleobiologyDatabaseParserTests
{
    [Fact]
    public void Reads_age_stage_diet_family_and_fossil_places_without_saving()
    {
        const string taxon = """
                             {"records":[{
                               "oid":"txn:43615","nam":"Tyrannosaurus rex","fml":"Tyrannosauridae",
                               "odl":"Saurischia","oei":"Maastrichtian","oli":"Maastrichtian",
                               "fea":72.1,"lla":66,"jdt":"carnivore"
                             }]}
                             """;
        const string occurrences = """
                                   {"records":[
                                     {"stp":"Montana","cnm":"United States","cc2":"US"},
                                     {"stp":"Alberta","cnm":"Canada","cc2":"CA"}
                                   ]}
                                   """;

        var suggestion = PaleobiologyDatabaseParser.Parse("Tyrannosaurus rex", taxon, occurrences);

        Assert.True(suggestion.Found);
        Assert.Equal("paleobiodb", suggestion.Source);
        Assert.Equal("https://paleobiodb.org/classic/basicTaxonInfo?taxon_no=43615", suggestion.SourceUrl);
        Assert.Equal("Tyrannosauridae", suggestion.Suggestions.Family);
        Assert.Equal("Saurischia", suggestion.Suggestions.Clade);
        Assert.Equal("dinosaur", suggestion.Suggestions.Group);
        Assert.Equal("Cretaceous", suggestion.Suggestions.Period);
        Assert.Equal("Late Cretaceous (Maastrichtian)", suggestion.Suggestions.PeriodStage);
        Assert.Equal(66m, suggestion.Suggestions.LivedMyaMin);
        Assert.Equal(72.1m, suggestion.Suggestions.LivedMyaMax);
        Assert.Equal("carnivore", suggestion.Suggestions.Diet);
        Assert.Equal(new[] { "north america" }, suggestion.Suggestions.FossilAreas);
        Assert.Equal("Montana, United States; Alberta, Canada", suggestion.Suggestions.FossilRegion);
        Assert.Contains(suggestion.FactSources, source => source.Fact == "lived" && source.SourceKind == "paleobiodb");
        Assert.Contains(suggestion.FactSources, source => source.Fact == "range");
        Assert.Null(suggestion.Suggestions.LengthMmMax);
    }

    [Fact]
    public void Missing_taxon_is_an_empty_suggestion()
    {
        var suggestion = PaleobiologyDatabaseParser.Parse("Nope", """{"records":[]}""", null);
        Assert.False(suggestion.Found);
        Assert.Empty(suggestion.FactSources);
        Assert.NotEmpty(suggestion.Warnings);
    }
}

public class ExtinctAnimalFormEndpointTests
{
    [Fact]
    public async Task Form_options_are_public_and_check_blocks_an_exact_name()
    {
        var repository = new NameRepository();
        repository.Names.Add(new ExtinctAnimalNameRow
        {
            Id = 3, CommonName = "Triceratops horridus", ScientificName = "Triceratops horridus",
            Status = AnimalStatus.Approved
        });
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();

        using var options = await client.GetAsync("/api/extinct/form-options");
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        using var optionsDocument = JsonDocument.Parse(await options.Content.ReadAsStringAsync());
        Assert.Contains(optionsDocument.RootElement.GetProperty("periods").EnumerateArray(),
            item => item.GetString() == "Quaternary");
        Assert.Contains(optionsDocument.RootElement.GetProperty("stages").EnumerateArray(),
            item => item.GetString() == "Pleistocene");
        Assert.Contains(optionsDocument.RootElement.GetProperty("groups").EnumerateArray(),
            item => item.GetString() == "dinosaur");
        Assert.Contains(optionsDocument.RootElement.GetProperty("periods").EnumerateArray(),
            item => item.GetString() == "Cretaceous");
        Assert.Contains(optionsDocument.RootElement.GetProperty("diets").EnumerateArray(),
            item => item.GetString() == "herbivore");
        Assert.Contains(optionsDocument.RootElement.GetProperty("locomotion").EnumerateArray(),
            item => item.GetString() == "quadrupedal");
        Assert.Contains(optionsDocument.RootElement.GetProperty("clades").EnumerateArray(),
            item => item.GetString() == "Ceratopsia");
        Assert.Equal("north america",
            optionsDocument.RootElement.GetProperty("fossilAreas").EnumerateArray().Single(item =>
                item.GetProperty("id").GetString() == "north america").GetProperty("id").GetString());
        var fossilAreas = optionsDocument.RootElement.GetProperty("fossilAreas").EnumerateArray().ToArray();
        Assert.Equal(13, fossilAreas.Length);
        Assert.Contains(fossilAreas, item => item.GetProperty("id").GetString() == "asia");
        Assert.Contains(fossilAreas, item => item.GetProperty("id").GetString() == "oceania");
        Assert.DoesNotContain(fossilAreas, item => item.GetProperty("id").GetString() == "australia");

        using var anonymous = await client.GetAsync("/api/extinct/check?scientificName=Triceratops%20horridus");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var check = new HttpRequestMessage(HttpMethod.Get,
            "/api/extinct/check?scientificName=Triceratops%20horridus");
        check.Headers.Add(AdminKey.HeaderName, ApiFactory.TesterKey);
        using var checkResponse = await client.SendAsync(check);
        using var checkDocument = JsonDocument.Parse(await checkResponse.Content.ReadAsStringAsync());
        Assert.True(checkDocument.RootElement.GetProperty("blocked").GetBoolean());
        Assert.Equal(3, checkDocument.RootElement.GetProperty("exact").GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Suggestions_are_returned_and_not_written()
    {
        var repository = new NameRepository();
        var database = new FakePaleobiologyDatabase();
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository).WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<IPaleobiologyDatabase>(database)));
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "/api/extinct/suggestions?scientificName=Tyrannosaurus%20rex");
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TesterKey);

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Tyrannosaurus rex", database.Requested);
        Assert.Equal("paleobiodb", document.RootElement.GetProperty("source").GetString());
        Assert.Equal("carnivore", document.RootElement.GetProperty("suggestions").GetProperty("diet").GetString());
        Assert.Empty(repository.Names);
    }

    [Fact]
    public async Task Wikipedia_import_returns_a_draft_for_testers()
    {
        var drafts = new FakeWikipediaDrafts();
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" }).WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<IExtinctAnimalWikipediaDrafts>(drafts)));
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/extinct/import/wikipedia?q=Tyrannosaurus");
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TesterKey);

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Tyrannosaurus", drafts.Query);
        Assert.Equal("https://en.wikipedia.org/wiki/Tyrannosaurus",
            document.RootElement.GetProperty("sourceUrl").GetString());
        Assert.Equal("https://upload.wikimedia.org/wikipedia/commons/rex.jpg",
            document.RootElement.GetProperty("thumbnail").GetProperty("url").GetString());
    }

    [Fact]
    public async Task Ai_text_draft_is_admin_only_and_leaves_filled_fields_empty()
    {
        var drafts = new RecordingDrafts();
        using var factory = new ApiFactory(aiTextDrafts: drafts);
        var client = factory.CreateClient();
        var body = new
        {
            name = "Tyrannosaurus rex",
            commonName = "Tyrannosaurus rex",
            profile = "Already written.",
            funFact = ""
        };

        using var tester = new HttpRequestMessage(HttpMethod.Post, "/api/extinct/ai/text-draft")
        {
            Content = JsonContent.Create(body)
        };
        tester.Headers.Add(AdminKey.HeaderName, ApiFactory.TesterKey);
        using var testerResponse = await client.SendAsync(tester);
        Assert.Equal(HttpStatusCode.Forbidden, testerResponse.StatusCode);

        using var admin = new HttpRequestMessage(HttpMethod.Post, "/api/extinct/ai/text-draft")
        {
            Content = JsonContent.Create(body)
        };
        admin.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);
        using var adminResponse = await client.SendAsync(admin);
        using var document = JsonDocument.Parse(await adminResponse.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("profile").ValueKind);
        Assert.Equal("It hunted.", document.RootElement.GetProperty("funFact").GetString());
        Assert.False(document.RootElement.TryGetProperty("dangerLevel", out _));
        Assert.False(document.RootElement.TryGetProperty("handlingOk", out _));
    }

    private sealed class NameRepository : IExtinctAnimalRepository
    {
        public List<ExtinctAnimalNameRow> Names { get; } = [];

        public Task<IReadOnlyList<ExtinctAnimalNameRow>> ListNamesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExtinctAnimalNameRow>>(Names);

        public Task<IReadOnlyList<ExtinctAnimal>> GetAllAsync(Role? viewer, string? period, string? diet,
            string? group, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExtinctAnimal>>([]);
        public Task<PagedResult<ExtinctAnimal>> GetPageAsync(Role? viewer, string? period, string? diet,
            string? group, int page, int pageSize, CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<ExtinctAnimal>.Create([], page, pageSize, 0));

        public Task<ExtinctAnimal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult<ExtinctAnimal?>(null);
        public Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<IReadOnlyList<ExtinctAnimalImage>> GetImagesByExtinctAnimalIdAsync(int dinosaurId, Role? viewer,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExtinctAnimalImage>>([]);

        public Task<ExtinctAnimalCreateResult> CreateAsync(CreateExtinctAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role submitter, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ExtinctAnimalWriteResult> UpdateAsync(int id, CreateExtinctAnimalRequest request,
            IReadOnlyList<AnimalImage> images, Role editor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ExtinctAnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ExtinctAnimal>> GetPendingAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExtinctAnimal>>([]);
        public Task<PagedResult<ExtinctAnimal>> GetPendingPageAsync(int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<ExtinctAnimal>.Create([], page, pageSize, 0));
        public Task<ExtinctAnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ExtinctAnimalReviewResult> RejectAsync(int id, string? note,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakePaleobiologyDatabase : IPaleobiologyDatabase
    {
        public string? Requested { get; private set; }

        public Task<ExtinctAnimalSuggestionResponse> LookupAsync(string scientificName,
            CancellationToken cancellationToken = default)
        {
            Requested = scientificName;
            return Task.FromResult(new ExtinctAnimalSuggestionResponse
            {
                ScientificName = scientificName,
                Found = true,
                Suggestions = new ExtinctAnimalSuggestionFields { Diet = "carnivore" }
            });
        }
    }

    private sealed class FakeWikipediaDrafts : IExtinctAnimalWikipediaDrafts
    {
        public string? Query { get; private set; }

        public Task<ExtinctAnimalWikipediaDraft?> ImportAsync(string query, CancellationToken cancellationToken = default)
        {
            Query = query;
            return Task.FromResult<ExtinctAnimalWikipediaDraft?>(new ExtinctAnimalWikipediaDraft
            {
                CommonName = "Tyrannosaurus",
                SourceUrl = "https://en.wikipedia.org/wiki/Tyrannosaurus",
                Thumbnail = new ExtinctAnimalThumbnailCandidate
                {
                    Url = "https://upload.wikimedia.org/wikipedia/commons/rex.jpg"
                }
            });
        }
    }

    private sealed class RecordingDrafts : IAiTextDrafts
    {
        public Task<AiTextDraftResponse> DraftAsync(AiTextDraftRequest request,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new AiTextDraftResponse(
                "A large theropod.",
                "It hunted.",
                "Tyrannosaurus",
                "Tyrannosaurus rex",
                [new AiTextDraftSource("Paper", "https://example.test/paper")],
                false,
                null,
                [],
                "high",
                "diurnal",
                "skittish",
                false));
        }
    }
}
