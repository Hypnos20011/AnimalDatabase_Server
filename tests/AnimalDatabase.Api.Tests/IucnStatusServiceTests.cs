using System.ComponentModel.DataAnnotations;
using System.Reflection;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Tests;

public class IucnStatusServiceTests
{
    [Theory]
    [InlineData("LC", "least concern")]
    [InlineData("lc", "least concern")]
    [InlineData("LR/lc", "least concern")]
    [InlineData("LR/LC", "least concern")]
    [InlineData("NT", "near threatened")]
    [InlineData("lr/nt", "near threatened")]
    [InlineData("VU", "vulnerable")]
    [InlineData("EN", "endangered")]
    [InlineData("CR", "critically endangered")]
    [InlineData("EW", "extinct in the wild")]
    [InlineData("EX", "extinct")]
    [InlineData("DD", "data deficient")]
    public void Category_codes_map_to_existing_status_strings(string code, string expected)
    {
        Assert.True(IucnStatusMapper.TryMap(code, out var status));
        Assert.Equal(expected, status);
    }

    [Theory]
    [InlineData("LR/cd")]
    [InlineData("NE")]
    [InlineData("unknown")]
    [InlineData(null)]
    public void Unmapped_codes_are_not_converted_to_statuses(string? code)
    {
        Assert.False(IucnStatusMapper.TryMap(code, out var status));
        Assert.Equal(string.Empty, status);
    }

    [Fact]
    public void Red_list_outputs_are_a_subset_of_the_existing_allowed_statuses()
    {
        var property = typeof(CreateAnimalRequest).GetProperty(nameof(CreateAnimalRequest.IucnStatus))!;
        var attribute = Assert.Single(property.GetCustomAttributesData(),
            data => data.AttributeType == typeof(AllowedValuesAttribute));
        var values = Assert.IsAssignableFrom<IEnumerable<CustomAttributeTypedArgument>>(
            attribute.ConstructorArguments[0].Value);
        var allowed = values.Select(value => value.Value?.ToString()).OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var mapped = new[] { "LC", "NT", "VU", "EN", "CR", "EW", "EX", "DD", "LR/lc", "LR/nt" }
            .Select(code =>
            {
                Assert.True(IucnStatusMapper.TryMap(code, out var status));
                return status;
            }).Append("not evaluated").ToHashSet(StringComparer.Ordinal);

        Assert.True(allowed.SetEquals(mapped));
    }

    [Fact]
    public void Possibly_extinct_critically_endangered_remains_critically_endangered()
    {
        var assessment = Assessment(5, "2024", true, "CR", "1", DateTimeOffset.UtcNow, possiblyExtinct: true);

        Assert.True(IucnStatusMapper.TryMap(assessment.CategoryCode, out var status));
        Assert.Equal("critically endangered", status);
    }

    [Fact]
    public void Picker_uses_latest_global_assessment_then_year_and_assessment_date()
    {
        var assessments = new[]
        {
            Assessment(1, "2025", false, "LC", "1", new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            Assessment(2, "2021", true, "VU", "1", new DateTimeOffset(2021, 2, 1, 0, 0, 0, TimeSpan.Zero)),
            Assessment(3, "2024", true, "NT", "2", new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            Assessment(4, "2023", true, "EN", "1", new DateTimeOffset(2023, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            Assessment(5, "2023", true, "CR", "1", new DateTimeOffset(2023, 12, 1, 0, 0, 0, TimeSpan.Zero))
        };

        var selected = IucnAssessmentPicker.Pick(assessments);

        Assert.Equal(5, selected!.AssessmentId);
    }

    [Fact]
    public void Picker_returns_null_without_a_latest_global_assessment()
    {
        Assert.Null(IucnAssessmentPicker.Pick([]));
        Assert.Null(IucnAssessmentPicker.Pick(
            [Assessment(1, "2024", false, "LC", "1", null), Assessment(2, "2024", true, "LC", "2", null)]));
    }

    [Fact]
    public async Task Name_resolution_uses_the_same_response_and_only_persists_a_missing_id_with_an_assessment()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1, "Panthera leo", null, "not evaluated");
        var client = new FakeIucnRedListClient();
        client.NameResults.Enqueue(FoundTaxon("panthera leo", "animalia", 15951,
            Assessment(510003, "2021", true, "EN", "1", new DateTimeOffset(2021, 10, 1, 0, 0, 0,
                TimeSpan.Zero))));
        var service = CreateService(store, client);

        var result = await service.RefreshAnimalAsync(1, false, CancellationToken.None);

        Assert.Equal(IucnRefreshOutcome.StatusChanged, result.Outcome);
        Assert.Equal("not evaluated", result.PreviousStatus);
        Assert.Equal("endangered", result.NewStatus);
        Assert.Equal(15951, store.Animals[1].IucnTaxonId);
        Assert.Single(store.Writes);
        Assert.True(store.Writes[0].TaxonIdWasNull);
        Assert.Equal(15951, store.Writes[0].TaxonId);
        Assert.Empty(client.SisIds);
        Assert.Equal(["Panthera leo"], client.ScientificNames);
    }

    [Fact]
    public async Task Name_resolution_rejects_non_animal_and_non_exact_matches()
    {
        foreach (var taxon in new[]
                 {
                     new IucnTaxonData(12, "Panthera leo", "PLANTAE", []),
                     new IucnTaxonData(12, "Panthera tigris", "ANIMALIA", [])
                 })
        {
            var store = new FakeIucnBackfillStore();
            store.Animals[1] = Animal(1, "Panthera leo", null, "least concern");
            var client = new FakeIucnRedListClient();
            client.NameResults.Enqueue(new IucnApiResult<IucnTaxonData>(IucnApiOutcome.Found, taxon));
            var service = CreateService(store, client);

            var result = await service.RefreshAnimalAsync(1, false, CancellationToken.None);

            Assert.Equal(IucnRefreshOutcome.NoTaxonId, result.Outcome);
            Assert.Empty(store.Writes);
            Assert.Null(store.Animals[1].IucnTaxonId);
        }
    }

    [Theory]
    [InlineData("Panthera")]
    [InlineData("Panthera leo subspecies alba extra")]
    [InlineData("Panthera sp.")]
    [InlineData("Panthera leo2")]
    [InlineData("Panthera × leo")]
    public async Task Non_species_names_are_skipped_without_a_name_request(string scientificName)
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1, scientificName, null, "least concern");
        var client = new FakeIucnRedListClient();
        var service = CreateService(store, client);

        var result = await service.RefreshAnimalAsync(1, false, CancellationToken.None);

        Assert.Equal(IucnRefreshOutcome.NoTaxonId, result.Outcome);
        Assert.Contains("species-level", result.ProblemReason);
        Assert.Empty(client.ScientificNames);
    }

    [Fact]
    public async Task No_assessment_keeps_a_hand_entered_status_and_writes_nothing()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1, "Panthera leo", null, "not evaluated");
        var client = new FakeIucnRedListClient();
        client.NameResults.Enqueue(new IucnApiResult<IucnTaxonData>(IucnApiOutcome.Found,
            new IucnTaxonData(15951, "Panthera leo", "ANIMALIA", [])));
        var service = CreateService(store, client);

        var result = await service.RefreshAnimalAsync(1, false, CancellationToken.None);

        Assert.Equal(IucnRefreshOutcome.NotAssessed, result.Outcome);
        Assert.Equal("not evaluated", store.Animals[1].IucnStatus);
        Assert.Null(store.Animals[1].IucnTaxonId);
        Assert.Empty(store.Writes);
    }

    [Fact]
    public async Task A_concurrent_taxon_id_change_is_not_overwritten()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1, "Panthera leo", null, "least concern");
        var client = new FakeIucnRedListClient
        {
            NameResponse = _ =>
            {
                store.Animals[1].IucnTaxonId = 999;
                return FoundTaxon("Panthera leo", "ANIMALIA", 15951,
                    Assessment(510003, "2021", true, "EN", "1", null));
            }
        };
        var service = CreateService(store, client);

        var result = await service.RefreshAnimalAsync(1, false, CancellationToken.None);

        Assert.Equal(IucnRefreshOutcome.Unchanged, result.Outcome);
        Assert.Equal(999, store.Animals[1].IucnTaxonId);
        Assert.Empty(store.Writes);
    }

    [Fact]
    public async Task Current_version_skips_and_force_rechecks_without_writing_unchanged_data()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1, "Panthera leo", 15951, "endangered", "iucn-red-list", 510003, 2021,
            "2026-2");
        var client = new FakeIucnRedListClient();
        client.SisResults.Enqueue(FoundTaxon("Panthera leo", "ANIMALIA", 15951,
            Assessment(510003, "2021", true, "EN", "1", null)));
        var service = CreateService(store, client);

        var current = await service.RefreshAnimalAsync(1, false, CancellationToken.None);
        var forced = await service.RefreshAnimalAsync(1, true, CancellationToken.None);

        Assert.Equal(IucnRefreshOutcome.AlreadyCurrent, current.Outcome);
        Assert.Equal(IucnRefreshOutcome.Unchanged, forced.Outcome);
        Assert.Single(client.SisIds);
        Assert.Empty(store.Writes);
        Assert.Equal(1, client.VersionCalls);
    }

    [Fact]
    public async Task A_new_version_updates_provenance_without_reporting_a_status_change()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1, "Panthera leo", 15951, "endangered");
        var client = new FakeIucnRedListClient();
        client.SisResults.Enqueue(FoundTaxon("Panthera leo", "ANIMALIA", 15951,
            Assessment(510003, "2021", true, "EN", "1", null)));
        var service = CreateService(store, client);

        var result = await service.RefreshAnimalAsync(1, false, CancellationToken.None);

        Assert.Equal(IucnRefreshOutcome.Updated, result.Outcome);
        Assert.Single(store.Writes);
        Assert.Equal("2026-2", store.Animals[1].IucnRedListVersion);
        Assert.Equal("iucn-red-list", store.Animals[1].IucnStatusSource);
    }

    [Fact]
    public async Task Domesticated_animals_do_not_make_version_or_taxon_requests()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1, "Canis lupus familiaris", 123, null);
        store.Animals[1].IsDomesticated = true;
        var client = new FakeIucnRedListClient();
        var service = CreateService(store, client);

        var result = await service.RefreshAnimalAsync(1, true, CancellationToken.None);

        Assert.Equal(IucnRefreshOutcome.SkippedDomesticated, result.Outcome);
        Assert.Equal(0, client.VersionCalls);
        Assert.Empty(client.SisIds);
        Assert.Empty(store.Writes);
    }

    [Fact]
    public async Task Unmapped_code_is_countable_and_logged_once_without_writing()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1, "Panthera leo", 15951, "not evaluated");
        store.Animals[2] = Animal(2, "Panthera tigris", 15950, "least concern");
        var client = new FakeIucnRedListClient();
        client.SisResults.Enqueue(FoundTaxon("Panthera leo", "ANIMALIA", 15951,
            Assessment(10, "2021", true, "LR/cd", "1", null)));
        client.SisResults.Enqueue(FoundTaxon("Panthera tigris", "ANIMALIA", 15950,
            Assessment(11, "2021", true, "LR/cd", "1", null)));
        var logger = new TestIucnLogger<IucnStatusService>();
        var service = CreateService(store, client, logger: logger);

        var first = await service.RefreshAnimalAsync(1, false, CancellationToken.None);
        var second = await service.RefreshAnimalAsync(2, false, CancellationToken.None);

        Assert.Equal(IucnRefreshOutcome.Unmapped, first.Outcome);
        Assert.Equal(IucnRefreshOutcome.Unmapped, second.Outcome);
        Assert.Empty(store.Writes);
        Assert.Single(logger.Messages, message => message.Contains("LR/cd", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Version_is_cached_and_failure_retries_after_ten_minutes()
    {
        var store = new FakeIucnBackfillStore();
        var client = new FakeIucnRedListClient();
        client.VersionResults.Enqueue(new IucnApiResult<string>(IucnApiOutcome.Unavailable));
        client.VersionResults.Enqueue(new IucnApiResult<string>(IucnApiOutcome.Found, "2026-2"));
        var clock = new TestIucnClock();
        var service = CreateService(store, client, clock: clock);

        Assert.Null(await service.GetCurrentRedListVersionAsync(CancellationToken.None));
        Assert.Null(await service.GetCurrentRedListVersionAsync(CancellationToken.None));
        Assert.Equal(1, client.VersionCalls);
        clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal("2026-2", await service.GetCurrentRedListVersionAsync(CancellationToken.None));
        Assert.Equal("2026-2", await service.GetCurrentRedListVersionAsync(CancellationToken.None));
        Assert.Equal(2, client.VersionCalls);
    }

    [Fact]
    public async Task Version_refresh_failure_keeps_the_last_good_version()
    {
        var store = new FakeIucnBackfillStore();
        var client = new FakeIucnRedListClient();
        client.VersionResults.Enqueue(new IucnApiResult<string>(IucnApiOutcome.Found, "2026-2"));
        client.VersionResults.Enqueue(new IucnApiResult<string>(IucnApiOutcome.Unavailable));
        var clock = new TestIucnClock();
        var service = CreateService(store, client, clock: clock);

        Assert.Equal("2026-2", await service.GetCurrentRedListVersionAsync(CancellationToken.None));
        clock.Advance(TimeSpan.FromHours(24));
        Assert.Equal("2026-2", await service.GetCurrentRedListVersionAsync(CancellationToken.None));
        Assert.Equal("2026-2", await service.GetCurrentRedListVersionAsync(CancellationToken.None));
        Assert.Equal(2, client.VersionCalls);
    }

    [Fact]
    public async Task Unavailable_taxon_response_is_failed_without_changing_the_fallback()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1, "Panthera leo", 15951, "not evaluated");
        var client = new FakeIucnRedListClient();
        client.SisResults.Enqueue(new IucnApiResult<IucnTaxonData>(IucnApiOutcome.Unavailable));
        var service = CreateService(store, client);

        var result = await service.RefreshAnimalAsync(1, false, CancellationToken.None);

        Assert.Equal(IucnRefreshOutcome.Failed, result.Outcome);
        Assert.Equal("not evaluated", store.Animals[1].IucnStatus);
        Assert.Empty(store.Writes);
        Assert.Single(client.SisIds);
    }

    [Fact]
    public async Task Import_enrichment_sets_red_list_fields_only_for_a_usable_assessment()
    {
        var store = new FakeIucnBackfillStore();
        var client = new FakeIucnRedListClient();
        client.NameResults.Enqueue(FoundTaxon("Panthera leo", "ANIMALIA", 15951,
            Assessment(510003, "2021", true, "EN", "1", null)));
        var service = CreateService(store, client);
        var result = new WikipediaImportResult
        {
            ScientificName = "Panthera leo",
            IucnStatus = "least concern"
        };

        await service.EnrichImportAsync(result);

        Assert.Equal(15951, result.IucnTaxonId);
        Assert.Equal("endangered", result.IucnStatus);
        Assert.Equal("iucn-red-list", result.IucnStatusSource);
        Assert.Equal(2021, result.IucnAssessmentYear);
    }

    [Fact]
    public async Task Import_fallback_is_preserved_when_the_client_is_unavailable_or_token_is_missing()
    {
        var store = new FakeIucnBackfillStore();
        var unavailableClient = new FakeIucnRedListClient();
        unavailableClient.NameResults.Enqueue(new IucnApiResult<IucnTaxonData>(IucnApiOutcome.Unavailable));
        var service = CreateService(store, unavailableClient);
        var fallback = new WikipediaImportResult { ScientificName = "Panthera leo", IucnStatus = "vulnerable" };

        await service.EnrichImportAsync(fallback);

        Assert.Equal("vulnerable", fallback.IucnStatus);
        Assert.Null(fallback.IucnStatusSource);
        Assert.Null(fallback.IucnTaxonId);

        var noTokenClient = new FakeIucnRedListClient();
        var noTokenService = CreateService(store, noTokenClient, token: " ");
        await noTokenService.EnrichImportAsync(fallback);
        Assert.Empty(noTokenClient.ScientificNames);
        Assert.Equal("vulnerable", fallback.IucnStatus);
    }

    [Fact]
    public async Task Client_exceptions_are_swallowed_and_logged_without_exposing_credentials()
    {
        var store = new FakeIucnBackfillStore();
        var client = new FakeIucnRedListClient
        {
            NameResponse = _ => throw new HttpRequestException("test-iucn-token-not-real")
        };
        var logger = new TestIucnLogger<IucnStatusService>();
        var service = CreateService(store, client, logger: logger);
        var result = new WikipediaImportResult { ScientificName = "Panthera leo", IucnStatus = "vulnerable" };

        await service.EnrichImportAsync(result);

        Assert.Equal("vulnerable", result.IucnStatus);
        Assert.Contains(logger.Messages, message => message.Contains("IUCN import enrichment failed"));
        Assert.DoesNotContain("test-iucn-token-not-real", string.Join(" ", logger.Messages));
    }

    private static IucnStatusService CreateService(FakeIucnBackfillStore store, FakeIucnRedListClient client,
        string token = "test-iucn-token-not-real", TestIucnLogger<IucnStatusService>? logger = null,
        TestIucnClock? clock = null)
    {
        clock ??= new TestIucnClock();
        var settings = Options.Create(new IucnSettings { ApiToken = token, VersionCacheHours = 24 });
        var breaker = new IucnUnauthorizedBreaker(new TestIucnLogger<IucnUnauthorizedBreaker>(), clock);
        return new IucnStatusService(store, client, breaker, settings, logger ?? new TestIucnLogger<IucnStatusService>(),
            clock);
    }

    private static IucnBackfillAnimal Animal(int id, string scientificName, int? taxonId, string? status,
        string? statusSource = null, int? assessmentId = null, int? assessmentYear = null, string? version = null) =>
        new()
        {
            Id = id,
            ScientificName = scientificName,
            IucnTaxonId = taxonId,
            IucnStatus = status,
            IucnStatusSource = statusSource,
            IucnAssessmentId = assessmentId,
            IucnAssessmentYear = assessmentYear,
            IucnRedListVersion = version
        };

    private static IucnApiResult<IucnTaxonData> FoundTaxon(string name, string kingdom, int id,
        params IucnAssessmentData[] assessments) =>
        new(IucnApiOutcome.Found, new IucnTaxonData(id, name, kingdom, assessments));

    private static IucnAssessmentData Assessment(int? id, string? year, bool latest, string code, string scope,
        DateTimeOffset? date, bool possiblyExtinct = false) =>
        new(id, year, latest, possiblyExtinct, code, date, [scope]);
}