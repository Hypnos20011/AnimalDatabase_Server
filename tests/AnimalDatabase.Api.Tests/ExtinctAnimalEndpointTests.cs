using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;

namespace AnimalDatabase.Api.Tests;

public class ExtinctAnimalEndpointTests
{
    private static readonly string[] ResponseFields =
    [
        "id", "commonName", "scientificName", "nameMeaning", "clade", "family", "group", "period", "periodStage",
        "livedMyaMin", "livedMyaMax", "diet", "locomotion", "lengthMmMin", "lengthMmMax", "heightMmMin",
        "heightMmMax", "weightGramsMin", "weightGramsMax", "wingspanMmMin", "wingspanMmMax", "fossilAreas",
        "fossilRegion", "discoveredYear", "extinctYear", "namedBy", "unknownFacts", "profile", "sourceUrl", "thumbnailUrl",
        "thumbnail", "thumbnailFocusX", "thumbnailFocusY", "status", "submittedBy", "reviewedAt", "reviewNote",
        "createdAt", "updatedAt"
    ];

    [Fact]
    public async Task List_uses_the_viewer_role_and_period_and_diet_filters()
    {
        var repository = new FakeExtinctAnimalRepository();
        repository.Add(Sample(1, "Tyrannosaurus rex", "Cretaceous", "carnivore"));
        repository.Add(Sample(2, "Stegosaurus stenops", "Jurassic", "herbivore"));
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/extinct?period=jurassic&diet=HERBIVORE");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var dinosaur = Assert.Single(document.RootElement.EnumerateArray());
        Assert.Equal("Stegosaurus stenops", dinosaur.GetProperty("commonName").GetString());
        Assert.False(dinosaur.TryGetProperty("factSources", out _));
        Assert.Equal(JsonValueKind.Null, dinosaur.GetProperty("lengthMmMin").ValueKind);
        Assert.Equal("north america", dinosaur.GetProperty("fossilAreas")[0].GetString());
        Assert.Equal((Viewer: (Role?)null, Period: "Jurassic", Diet: "herbivore", Group: (string?)null),
            repository.ListCalls.Single());

        using var invalid = await client.GetAsync("/api/extinct?period=nope");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Single(repository.ListCalls);

        foreach (var invalidQuery in new[] { "?page=0", "?pageSize=0", "?pageSize=101", "?page=invalid" })
        {
            using var invalidPage = await client.GetAsync("/api/extinct" + invalidQuery);
            Assert.Equal(HttpStatusCode.BadRequest, invalidPage.StatusCode);
        }

        Assert.Empty(repository.PageCalls);
    }

    [Fact]
    public async Task Detail_returns_the_contract_fields_and_fact_sources()
    {
        var repository = new FakeExtinctAnimalRepository();
        var sample = Sample(7, "Tyrannosaurus rex", "Cretaceous", "carnivore");
        sample.Thumbnail = new MediaPresentation
        {
            Src = "/media/ab/abcd-960.webp",
            Srcset = "/media/ab/abcd-960.webp 960w",
            Width = 960,
            Height = 640
        };
        sample.FactSources =
        [
            new AnimalFactSource
            {
                Fact = "diet",
                SourceKind = "wikipedia",
                Label = "English Wikipedia",
                SourceUrl = "https://en.wikipedia.org/wiki/Tyrannosaurus"
            }
        ];
        repository.Add(sample);
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/extinct/7");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var dinosaur = document.RootElement;
        foreach (var field in ResponseFields)
        {
            Assert.True(dinosaur.TryGetProperty(field, out _), $"Missing JSON field {field}.");
        }

        var source = Assert.Single(dinosaur.GetProperty("factSources").EnumerateArray());
        Assert.Equal("diet", source.GetProperty("fact").GetString());
        Assert.Equal("wikipedia", source.GetProperty("sourceKind").GetString());
        Assert.Equal("/media/ab/abcd-960.webp", dinosaur.GetProperty("thumbnail").GetProperty("src").GetString());
        Assert.Equal(960, dinosaur.GetProperty("thumbnail").GetProperty("width").GetInt32());
        Assert.Equal(640, dinosaur.GetProperty("thumbnail").GetProperty("height").GetInt32());

        using var missing = await client.GetAsync("/api/extinct/99");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Anonymous_list_does_not_include_pending_dinosaurs()
    {
        var repository = new FakeExtinctAnimalRepository();
        repository.Add(Sample(1, "Visible", "Cretaceous", "carnivore", AnimalStatus.Approved));
        repository.Add(Sample(2, "Hidden", "Cretaceous", "carnivore", AnimalStatus.Pending));
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/extinct");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var dinosaur = Assert.Single(document.RootElement.EnumerateArray());
        Assert.Equal("Visible", dinosaur.GetProperty("commonName").GetString());
        Assert.Null(repository.ListCalls.Single().Viewer);
    }

    [Fact]
    public async Task List_returns_a_filtered_page_when_paging_is_requested()
    {
        var repository = new FakeExtinctAnimalRepository();
        repository.Add(Sample(1, "First", "Jurassic", "herbivore"));
        repository.Add(Sample(2, "Second", "Jurassic", "herbivore"));
        repository.Add(Sample(3, "Other", "Cretaceous", "carnivore"));
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/extinct?period=jurassic&page=2&pageSize=1");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var envelope = document.RootElement;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, Assert.Single(envelope.GetProperty("items").EnumerateArray())
            .GetProperty("id").GetInt32());
        Assert.Equal(2, envelope.GetProperty("totalCount").GetInt32());
        Assert.Equal((2, 1), Assert.Single(repository.PageCalls));
    }

    [Theory]
    [InlineData("?page=2", 2, Pagination.DefaultPageSize)]
    [InlineData("?pageSize=2", Pagination.DefaultPage, 2)]
    public async Task Extinct_list_with_one_paging_value_uses_the_default_for_the_other(string query, int page,
        int pageSize)
    {
        var repository = new FakeExtinctAnimalRepository();
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/extinct" + query);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(page, document.RootElement.GetProperty("page").GetInt32());
        Assert.Equal(pageSize, document.RootElement.GetProperty("pageSize").GetInt32());
        Assert.Equal((page, pageSize), Assert.Single(repository.PageCalls));
    }

    [Fact]
    public async Task Paged_extinct_list_hides_pending_dinosaurs_from_anonymous_viewers()
    {
        var repository = new FakeExtinctAnimalRepository();
        repository.Add(Sample(1, "Visible", "Cretaceous", "carnivore", AnimalStatus.Approved));
        repository.Add(Sample(2, "Hidden", "Cretaceous", "carnivore", AnimalStatus.Pending));
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/extinct?page=1&pageSize=10");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var dinosaur = Assert.Single(document.RootElement.GetProperty("items").EnumerateArray());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Visible", dinosaur.GetProperty("commonName").GetString());
        Assert.Equal(1, document.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Null(repository.ListCalls.Single().Viewer);
        Assert.Equal((1, 10), Assert.Single(repository.PageCalls));
    }

    [Fact]
    public async Task Pending_extinct_review_list_without_paging_values_returns_an_array()
    {
        var repository = new FakeExtinctAnimalRepository();
        repository.Add(Sample(1, "First", "Cretaceous", "carnivore", AnimalStatus.Pending));
        repository.Add(Sample(2, "Second", "Cretaceous", "carnivore", AnimalStatus.Pending));
        repository.Add(Sample(3, "Approved", "Cretaceous", "carnivore", AnimalStatus.Approved));
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/extinct/review");
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([1, 2], document.RootElement.EnumerateArray()
            .Select(dinosaur => dinosaur.GetProperty("id").GetInt32()).Order());
    }

    [Fact]
    public async Task Pending_extinct_review_list_returns_a_paged_envelope()
    {
        var repository = new FakeExtinctAnimalRepository();
        repository.Add(Sample(1, "First", "Cretaceous", "carnivore", AnimalStatus.Pending));
        repository.Add(Sample(2, "Second", "Cretaceous", "carnivore", AnimalStatus.Pending));
        repository.Add(Sample(3, "Approved", "Cretaceous", "carnivore", AnimalStatus.Approved));
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/extinct/review?page=2&pageSize=1");
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);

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
    public async Task Pending_extinct_review_list_validates_pagination()
    {
        var repository = new FakeExtinctAnimalRepository();
        repository.Add(Sample(1, "First", "Cretaceous", "carnivore", AnimalStatus.Pending));
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();

        foreach (var invalidQuery in new[] { "?page=0", "?pageSize=0", "?pageSize=101", "?page=invalid" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/extinct/review" + invalidQuery);
            request.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Empty(repository.PageCalls);
    }

    [Fact]
    public async Task Create_and_update_follow_the_animal_submission_rules()
    {
        var repository = new FakeExtinctAnimalRepository();
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();

        using var anonymous = await client.PostAsJsonAsync("/api/extinct", Body());
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var missingArea = new HttpRequestMessage(HttpMethod.Post, "/api/extinct")
        {
            Content = JsonContent.Create(Body(fossilAreas: []))
        };
        missingArea.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);
        using var missingAreaResponse = await client.SendAsync(missingArea);
        Assert.Equal(HttpStatusCode.BadRequest, missingAreaResponse.StatusCode);

        using var createdRequest = new HttpRequestMessage(HttpMethod.Post, "/api/extinct")
        {
            Content = JsonContent.Create(Body())
        };
        createdRequest.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);
        using var created = await client.SendAsync(createdRequest);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        Assert.Equal("approved", createdDocument.RootElement.GetProperty("status").GetString());
        Assert.Equal("admin", createdDocument.RootElement.GetProperty("submittedBy").GetString());
        Assert.False(createdDocument.RootElement.TryGetProperty("images", out _));
        var id = createdDocument.RootElement.GetProperty("id").GetInt32();
        Assert.Equal("/api/extinct/" + id, created.Headers.Location?.AbsolutePath);

        using var testerRequest = new HttpRequestMessage(HttpMethod.Post, "/api/extinct")
        {
            Content = JsonContent.Create(Body(commonName: "Pending rex", scientificName: "Rex pending",
                fossilAreas: ["asia"]))
        };
        testerRequest.Headers.Add(AdminKey.HeaderName, ApiFactory.TesterKey);
        using var testerCreated = await client.SendAsync(testerRequest);
        Assert.Equal(HttpStatusCode.Created, testerCreated.StatusCode);
        var pending = repository.Items.Single(dinosaur => dinosaur.CommonName == "Pending rex");
        Assert.Equal(AnimalStatus.Pending, pending.Status);
        Assert.Empty(pending.FossilAreas);

        using var updateRequest = new HttpRequestMessage(HttpMethod.Put, "/api/extinct/" + id)
        {
            Content = JsonContent.Create(Body(commonName: "Tyrannosaurus", fossilRegion: "Montana, USA"))
        };
        updateRequest.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);
        using var updated = await client.SendAsync(updateRequest);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var updatedDocument = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        Assert.Equal("Tyrannosaurus", updatedDocument.RootElement.GetProperty("commonName").GetString());
        Assert.Equal("Montana, USA", updatedDocument.RootElement.GetProperty("fossilRegion").GetString());
    }

    [Fact]
    public async Task Fossil_areas_still_accept_legacy_Oceania_and_Asia()
    {
        var repository = new FakeExtinctAnimalRepository();
        using var factory = new ApiFactory(dinosaurRepository: repository);
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/extinct")
        {
            Content = JsonContent.Create(Body(fossilAreas: ["oceania", "asia"]))
        };
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);

        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(["oceania", "asia"], document.RootElement.GetProperty("fossilAreas")
            .EnumerateArray().Select(item => item.GetString()));
    }

    [Fact]
    public async Task Review_requires_a_fossil_area_before_approval()
    {
        var repository = new FakeExtinctAnimalRepository();
        var pending = Sample(4, "Awaiting review", "Triassic", "omnivore", AnimalStatus.Pending);
        pending.FossilAreas = [];
        repository.Add(pending);
        using var factory = new ApiFactory(dinosaurRepository: repository);
        var client = factory.CreateClient();

        using var blocked = new HttpRequestMessage(HttpMethod.Post, "/api/extinct/review/4/approve");
        blocked.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);
        using var blockedResponse = await client.SendAsync(blocked);
        Assert.Equal(HttpStatusCode.BadRequest, blockedResponse.StatusCode);

        pending.FossilAreas = ["europe"];
        using var approved = new HttpRequestMessage(HttpMethod.Post, "/api/extinct/review/4/approve");
        approved.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);
        using var approvedResponse = await client.SendAsync(approved);
        Assert.Equal(HttpStatusCode.NoContent, approvedResponse.StatusCode);
        Assert.Equal(AnimalStatus.Approved, repository.Items.Single().Status);
    }

    [Fact]
    public async Task Admin_update_rejects_trimmed_case_insensitive_scientific_name_duplicates_without_saving()
    {
        var repository = new FakeExtinctAnimalRepository();
        repository.Add(Sample(1, "Tyrannosaurus rex", "Cretaceous", "carnivore"));
        repository.Add(Sample(2, "Other species", "Jurassic", "herbivore"));
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/extinct/2")
        {
            Content = JsonContent.Create(Body("Other species", " TYRANNOSAURUS REX "))
        };
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("Tyrannosaurus rex (id 1)", await response.Content.ReadAsStringAsync());
        Assert.Equal("Other species", repository.Items.Single(item => item.Id == 2).ScientificName);
    }

    [Fact]
    public async Task Admin_create_rejects_trimmed_case_insensitive_scientific_name_duplicates_without_saving()
    {
        var repository = new FakeExtinctAnimalRepository();
        repository.Add(Sample(1, "Tyrannosaurus rex", "Cretaceous", "carnivore"));
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/extinct")
        {
            Content = JsonContent.Create(Body("Different common name", " TYRANNOSAURUS REX "))
        };
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TestKey);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("Tyrannosaurus rex (id 1)", await response.Content.ReadAsStringAsync());
        Assert.Single(repository.Items);
    }

    [Fact]
    public async Task Tester_create_does_not_reveal_a_rejected_extinct_duplicate()
    {
        var repository = new FakeExtinctAnimalRepository();
        var rejected = Sample(9, "Hidden rejected dinosaur", "Jurassic", "herbivore", AnimalStatus.Rejected);
        rejected.ScientificName = "Secretosaurus occultus";
        repository.Add(rejected);
        using var factory = new ApiFactory(settings: new() { ["Extinct:AdminOnly"] = "false" },
            dinosaurRepository: repository);
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/extinct")
        {
            Content = JsonContent.Create(Body("New dinosaur", "Secretosaurus occultus", fossilAreas: ["asia"]))
        };
        request.Headers.Add(AdminKey.HeaderName, ApiFactory.TesterKey);

        using var response = await client.SendAsync(request);
        var message = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("An extinct animal with this scientific name already exists.", message);
        Assert.DoesNotContain("Hidden rejected dinosaur", message);
        Assert.DoesNotContain("id 9", message);
        Assert.Single(repository.Items);
    }

    private static ExtinctAnimal Sample(int id, string name, string period, string diet,
        string status = AnimalStatus.Approved)
    {
        return new ExtinctAnimal
        {
            Id = id,
            CommonName = name,
            ScientificName = name,
            NameMeaning = "tyrant lizard king",
            Clade = "Theropoda",
            Family = "Tyrannosauridae",
            Period = period,
            PeriodStage = "Late Cretaceous (Maastrichtian)",
            Diet = diet,
            Locomotion = "bipedal",
            FossilAreas = ["north america"],
            FossilRegion = "western North America",
            UnknownFacts = [],
            Profile = "A dinosaur.\n\nFun fact: Named from fossils.",
            SourceUrl = "https://en.wikipedia.org/wiki/Tyrannosaurus",
            Status = status,
            SubmittedBy = "admin",
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            UpdatedAt = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc)
        };
    }

    private static Dictionary<string, object?> Body(string commonName = "Tyrannosaurus rex",
        string scientificName = "Tyrannosaurus rex", string? fossilRegion = "western North America",
        string[]? fossilAreas = null)
    {
        return new Dictionary<string, object?>
        {
            ["commonName"] = commonName,
            ["scientificName"] = scientificName,
            ["nameMeaning"] = "tyrant lizard king",
            ["clade"] = "Theropoda",
            ["family"] = "Tyrannosauridae",
            ["group"] = "dinosaur",
            ["period"] = "Cretaceous",
            ["periodStage"] = "Late Cretaceous (Maastrichtian)",
            ["diet"] = "carnivore",
            ["locomotion"] = "bipedal",
            ["fossilRegion"] = fossilRegion,
            ["fossilAreas"] = fossilAreas ?? ["north america"],
            ["unknownFacts"] = Array.Empty<string>(),
            ["images"] = Array.Empty<object>(),
            ["profile"] = "A large theropod.\n\nFun fact: The name means tyrant lizard king.",
            ["sourceUrl"] = "https://en.wikipedia.org/wiki/Tyrannosaurus"
        };
    }

    private sealed class FakeExtinctAnimalRepository : IExtinctAnimalRepository
    {
        private readonly Dictionary<int, List<AnimalFactSource>?> _factSources = new();
        private int _nextId = 10;

        public List<ExtinctAnimal> Items { get; } = [];
        public List<(Role? Viewer, string? Period, string? Diet, string? Group)> ListCalls { get; } = [];
        public List<(int Page, int PageSize)> PageCalls { get; } = [];

        public void Add(ExtinctAnimal dinosaur)
        {
            _factSources[dinosaur.Id] = dinosaur.FactSources;
            dinosaur.FactSources = null;
            Items.Add(dinosaur);
            _nextId = Math.Max(_nextId, dinosaur.Id + 1);
        }

        public Task<IReadOnlyList<ExtinctAnimal>> GetAllAsync(Role? viewer, string? period, string? diet, string? group,
            CancellationToken cancellationToken = default)
        {
            ListCalls.Add((viewer, period, diet, group));
            var statuses = AnimalVisibility.StatusesFor(viewer);
            IEnumerable<ExtinctAnimal> rows = Items.Where(dinosaur => statuses.Contains(dinosaur.Status));
            if (period is not null)
            {
                rows = rows.Where(dinosaur => dinosaur.Period == period);
            }

            if (diet is not null)
            {
                rows = rows.Where(dinosaur => dinosaur.Diet == diet);
            }

            if (group is not null)
            {
                rows = rows.Where(dinosaur => dinosaur.Group == group);
            }

            return Task.FromResult<IReadOnlyList<ExtinctAnimal>>(rows.OrderBy(dinosaur => dinosaur.CommonName)
                .ThenBy(dinosaur => dinosaur.Id).ToList());
        }

        public async Task<PagedResult<ExtinctAnimal>> GetPageAsync(Role? viewer, string? period, string? diet,
            string? group, int page, int pageSize, CancellationToken cancellationToken = default)
        {
            PageCalls.Add((page, pageSize));
            var all = await GetAllAsync(viewer, period, diet, group, cancellationToken);
            var items = all.Skip((int)Math.Min(int.MaxValue, (long)(page - 1) * pageSize)).Take(pageSize).ToList();
            return PagedResult<ExtinctAnimal>.Create(items, page, pageSize, all.Count);
        }

        public Task<ExtinctAnimal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken = default)
        {
            var dinosaur = Items.FirstOrDefault(item =>
                item.Id == id && AnimalVisibility.StatusesFor(viewer).Contains(item.Status));
            if (dinosaur is not null)
            {
                dinosaur.FactSources = _factSources.GetValueOrDefault(id) ?? [];
            }

            return Task.FromResult(dinosaur);
        }

        public Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.Any(item => item.Id == id && AnimalVisibility.StatusesFor(viewer).Contains(item.Status)));

        public Task<IReadOnlyList<ExtinctAnimalImage>> GetImagesByExtinctAnimalIdAsync(int dinosaurId, Role? viewer,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExtinctAnimalImage>>([]);

        public Task<ExtinctAnimalCreateResult> CreateAsync(CreateExtinctAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role submitter, CancellationToken cancellationToken = default)
        {
            var duplicate = ScientificNameDuplicateMatcher.Find(request.ScientificName, ScientificNameCandidates());
            if (duplicate is not null)
            {
                return Task.FromResult(new ExtinctAnimalCreateResult(ExtinctAnimalCreateStatus.DuplicateScientificName, null,
                    duplicate));
            }

            var dinosaur = FromRequest(request, _nextId++, submitter);
            Add(dinosaur);
            dinosaur.FactSources = _factSources[dinosaur.Id] ?? [];
            return Task.FromResult(new ExtinctAnimalCreateResult(ExtinctAnimalCreateStatus.Created, dinosaur));
        }

        public Task<ExtinctAnimalWriteResult> UpdateAsync(int id, CreateExtinctAnimalRequest request,
            IReadOnlyList<AnimalImage> images, Role editor, CancellationToken cancellationToken = default)
        {
            var existing = Items.FirstOrDefault(item => item.Id == id);
            if (existing is null)
            {
                return Task.FromResult(new ExtinctAnimalWriteResult(ExtinctAnimalWriteStatus.NotFound, null));
            }

            if (editor == Role.Tester && existing.Status != AnimalStatus.Pending)
            {
                return Task.FromResult(new ExtinctAnimalWriteResult(ExtinctAnimalWriteStatus.Forbidden, null));
            }

            if (!string.Equals(existing.ScientificName?.Trim(), request.ScientificName?.Trim(),
                    StringComparison.OrdinalIgnoreCase))
            {
                var duplicate = ScientificNameDuplicateMatcher.Find(request.ScientificName, ScientificNameCandidates(),
                    id);
                if (duplicate is not null)
                {
                    return Task.FromResult(new ExtinctAnimalWriteResult(
                        ExtinctAnimalWriteStatus.DuplicateScientificName, null, duplicate));
                }
            }

            var updated = FromRequest(request, id, editor == Role.Admin ? Role.Admin : Role.Tester);
            updated.Status = existing.Status;
            updated.SubmittedBy = existing.SubmittedBy;
            updated.CreatedAt = existing.CreatedAt;
            Items.Remove(existing);
            Add(updated);
            updated.FactSources = _factSources[id] ?? [];
            return Task.FromResult(new ExtinctAnimalWriteResult(ExtinctAnimalWriteStatus.Updated, updated));
        }

        public Task<ExtinctAnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExtinctAnimalDeleteResult(ExtinctAnimalDeleteStatus.NotFound));

        public Task<IReadOnlyList<ExtinctAnimal>> GetPendingAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExtinctAnimal>>(Items.Where(item => item.Status == AnimalStatus.Pending).ToList());

        public async Task<PagedResult<ExtinctAnimal>> GetPendingPageAsync(int page, int pageSize,
            CancellationToken cancellationToken = default)
        {
            var pending = (await GetPendingAsync(cancellationToken)).OrderBy(item => item.CreatedAt)
                .ThenBy(item => item.Id).ToList();
            var items = pending.Skip((int)Math.Min(int.MaxValue, (long)(page - 1) * pageSize)).Take(pageSize).ToList();
            return PagedResult<ExtinctAnimal>.Create(items, page, pageSize, pending.Count);
        }

        public Task<IReadOnlyList<ExtinctAnimalNameRow>> ListNamesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExtinctAnimalNameRow>>(Items.Select(item => new ExtinctAnimalNameRow
            {
                Id = item.Id,
                CommonName = item.CommonName,
                ScientificName = item.ScientificName,
                Status = item.Status
            }).ToList());

        public Task<ExtinctAnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken = default)
        {
            var dinosaur = Items.FirstOrDefault(item => item.Id == id);
            if (dinosaur is null)
            {
                return Task.FromResult(new ExtinctAnimalReviewResult(ExtinctAnimalReviewStatus.NotFound));
            }

            if (dinosaur.Status != AnimalStatus.Pending)
            {
                return Task.FromResult(new ExtinctAnimalReviewResult(ExtinctAnimalReviewStatus.NotPending));
            }

            dinosaur.Status = AnimalStatus.Approved;
            dinosaur.ReviewedAt = DateTime.UtcNow;
            return Task.FromResult(new ExtinctAnimalReviewResult(ExtinctAnimalReviewStatus.Done));
        }

        public Task<ExtinctAnimalReviewResult> RejectAsync(int id, string? note,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExtinctAnimalReviewResult(ExtinctAnimalReviewStatus.NotFound));

        private IEnumerable<ScientificNameDuplicate> ScientificNameCandidates() => Items
            .Select(item => new ScientificNameDuplicate(item.Id, item.CommonName, item.ScientificName ?? "",
                item.Status));

        private ExtinctAnimal FromRequest(CreateExtinctAnimalRequest request, int id, Role submitter)
        {
            var dinosaur = new ExtinctAnimal
            {
                Id = id,
                CommonName = request.CommonName,
                ScientificName = request.ScientificName,
                NameMeaning = request.NameMeaning,
                Clade = request.Clade,
                Family = request.Family,
                Group = request.Group,
                Period = request.Period,
                PeriodStage = request.PeriodStage,
                LivedMyaMin = request.LivedMyaMin,
                LivedMyaMax = request.LivedMyaMax,
                Diet = request.Diet,
                Locomotion = request.Locomotion,
                LengthMmMin = request.LengthMmMin,
                LengthMmMax = request.LengthMmMax,
                HeightMmMin = request.HeightMmMin,
                HeightMmMax = request.HeightMmMax,
                WeightGramsMin = request.WeightGramsMin,
                WeightGramsMax = request.WeightGramsMax,
                WingspanMmMin = request.WingspanMmMin,
                WingspanMmMax = request.WingspanMmMax,
                FossilAreas = request.FossilAreas.ToList(),
                FossilRegion = request.FossilRegion,
                DiscoveredYear = request.DiscoveredYear,
                ExtinctYear = request.ExtinctYear,
                NamedBy = request.NamedBy,
                UnknownFacts = request.UnknownFacts.ToList(),
                Profile = request.Profile,
                SourceUrl = request.SourceUrl,
                FactSources = request.FactSources,
                Status = submitter == Role.Admin ? AnimalStatus.Approved : AnimalStatus.Pending,
                SubmittedBy = submitter == Role.Admin ? "admin" : "tester",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            return dinosaur;
        }
    }
}
