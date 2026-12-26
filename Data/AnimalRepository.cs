using System.Text.Json;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;
using Dapper;
using MySqlConnector;

namespace AnimalDatabase.Api.Data;

public class AnimalRepository : IAnimalRepository, IHabitatTypeReviewRepository
{
    internal const string ScientificNameUniqueIndex = "uq_animals_scientific_name_normalized";

    internal const string FindScientificNameDuplicateSql =
        "SELECT id AS Id, common_name AS CommonName, scientific_name AS ScientificName, status AS Status " +
        "FROM animals WHERE scientific_name_normalized = LOWER(TRIM(@ScientificName)) COLLATE utf8mb4_bin " +
        "AND (@ExcludedAnimalId IS NULL OR id <> @ExcludedAnimalId) " +
        "ORDER BY CASE WHEN status = 'approved' THEN 0 ELSE 1 END, id LIMIT 1";
    internal const string SelectAnimals =
        "SELECT a.id," +
        " a.created_at," +
        " a.updated_at," +
        " a.common_name," +
        "a.scientific_name," +
        " a.family," +
        " a.taxonomic_class," +
        "a.length_mm_min," +
        " a.length_mm_max," +
        " a.wingspan_mm_min," +
        " a.wingspan_mm_max," +
        " a.leg_span_mm_min," +
        " a.leg_span_mm_max," +
        " a.height_mm_min," +
        " a.height_mm_max," +
        "a.weight_grams_min," +
        " a.weight_grams_max," +
        " a.lifespan_months_min," +
        " a.lifespan_months_max,a.iucn_status, a.iucn_taxon_id," +
        " a.iucn_status_source, a.iucn_assessment_id, a.iucn_assessment_year, a.iucn_red_list_version," +
        " a.unknown_facts AS unknown_facts_json," +
        " a.habitat," +
        " a.range_region, a.danger_level, a.activity_pattern, a.skittishness, a.handling_ok," +
        " a.range_kind AS range_kind_storage," +
        " a.profile," +
        "a.source_url, " +
        "a.status, a.submitted_by, a.reviewed_at, a.review_note, " +
        "ti.url AS thumbnail_url, ti.focus_x AS thumbnail_focus_x, ti.focus_y AS thumbnail_focus_y, " +
        "tm.content_hash AS thumbnail_content_hash, " +
        "tm.variant_widths AS thumbnail_variant_widths, tm.width AS thumbnail_width, " +
        "tm.height AS thumbnail_height FROM animals a " +
        "LEFT JOIN animal_images ti ON ti.id = (SELECT i.id FROM animal_images i " +
        "WHERE i.animal_id = a.id ORDER BY i.sort_order, i.id LIMIT 1) " +
        "LEFT JOIN image_media tm ON tm.source_url = ti.url COLLATE utf8mb4_bin AND tm.status = 'ready'";

    internal const string ClearIucnProvenanceSql = """
                                                   UPDATE animals
                                                   SET iucn_status_source = NULL, iucn_assessment_id = NULL,
                                                       iucn_assessment_year = NULL, iucn_red_list_version = NULL
                                                   WHERE id = @Id
                                                     AND NOT (iucn_status <=> @IucnStatus AND iucn_taxon_id <=> @IucnTaxonId)
                                                   """;

    internal const string AnimalCountSql = "SELECT COUNT(*) FROM animals a WHERE a.status IN @Statuses";
    internal const string AnimalPageSql =
        SelectAnimals + " WHERE a.status IN @Statuses ORDER BY a.common_name, a.id LIMIT @PageSize OFFSET @Offset";
    internal const string PendingAnimalCountSql = "SELECT COUNT(*) FROM animals WHERE status = @Status";
    internal const string PendingAnimalPageSql =
        SelectAnimals + " WHERE a.status = @Status ORDER BY a.created_at, a.id LIMIT @PageSize OFFSET @Offset";

    private readonly string _connectionString;
    private readonly IMediaStorage _mediaStorage;

    public AnimalRepository(IConfiguration configuration, IMediaStorage mediaStorage)
    {
        _connectionString = configuration.GetConnectionString("AnimalDatabase")
                            ?? throw new InvalidOperationException("Connection string 'AnimalDatabase' not found.");
        _mediaStorage = mediaStorage;
    }

    public async Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<Animal>(Command(
            $"{SelectAnimals} WHERE a.status IN @Statuses ORDER BY common_name",
            cancellationToken, new { Statuses = AnimalVisibility.StatusesFor(viewer) }));
        var animals = rows.ToList();
        await LoadHabitatTypesAsync(connection, animals, cancellationToken);
        await LoadRangeAreasAsync(connection, animals, cancellationToken);
        SetThumbnails(animals);
        return animals;
    }

    public async Task<PagedResult<Animal>> GetPageAsync(Role? viewer, int page, int pageSize,
        CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var statuses = AnimalVisibility.StatusesFor(viewer);
        var totalCount = await connection.ExecuteScalarAsync<long>(Command(AnimalCountSql, cancellationToken,
            new { Statuses = statuses }));
        var rows = await connection.QueryAsync<Animal>(Command(AnimalPageSql, cancellationToken,
            new { Statuses = statuses, PageSize = pageSize, Offset = Offset(page, pageSize) }));
        var animals = rows.ToList();
        await LoadHabitatTypesAsync(connection, animals, cancellationToken);
        await LoadRangeAreasAsync(connection, animals, cancellationToken);
        SetThumbnails(animals);
        return PagedResult<Animal>.Create(animals, page, pageSize, totalCount);
    }

    public async Task<Animal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var animal = await connection.QuerySingleOrDefaultAsync<Animal>(Command(
            $"{SelectAnimals} WHERE a.id = @Id AND a.status IN @Statuses",
            cancellationToken, new { Id = id, Statuses = AnimalVisibility.StatusesFor(viewer) }));
        if (animal is null)
        {
            return null;
        }

        await LoadHabitatTypesAsync(connection, [animal], cancellationToken);
        await LoadRangeAreasAsync(connection, [animal], cancellationToken);
        await LoadFactSourcesAsync(connection, animal, cancellationToken);
        SetThumbnail(animal);
        return animal;
    }

    public async Task<IReadOnlyList<string>> GetEndemicPlacesAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var places = await connection.QueryAsync<string>(Command(
            "SELECT range_region FROM animals " +
            "WHERE range_kind = @RangeKind AND status IN @Statuses " +
            "AND range_region IS NOT NULL AND TRIM(range_region) <> ''",
            cancellationToken,
            new
            {
                RangeKind = RangeKindCatalog.ToStorage(RangeKindCatalog.EndemicTo),
                Statuses = AnimalVisibility.StatusesFor(Role.Admin)
            }));
        return EndemicRangeNormalizer.NormalizeDistinctPlaces(places);
    }

    public async Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var count = await connection.ExecuteScalarAsync<int>(Command(
            "SELECT COUNT(*) FROM animals WHERE id = @Id AND status IN @Statuses",
            cancellationToken,
            new { Id = id, Statuses = AnimalVisibility.StatusesFor(viewer) }));
        return count > 0;
    }

    public async Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer,
        CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<AnimalImage>(Command(
            "SELECT i.*, m.content_hash AS media_content_hash, m.variant_widths AS media_variant_widths, " +
            "m.width AS media_width, m.height AS media_height FROM animal_images i " +
            "JOIN animals a ON a.id = i.animal_id " +
            "LEFT JOIN image_media m ON m.source_url = i.url COLLATE utf8mb4_bin AND m.status = 'ready' " +
            "WHERE i.animal_id = @AnimalId AND a.status IN @Statuses ORDER BY i.sort_order, i.id",
            cancellationToken, new { AnimalId = animalId, Statuses = AnimalVisibility.StatusesFor(viewer) }));
        var images = rows.ToList();
        foreach (var image in images)
        {
            image.Media = MediaPresentationFactory.Create(image.MediaContentHash, image.MediaVariantWidths,
                image.MediaWidth, image.MediaHeight, _mediaStorage);
        }

        return images;
    }

    public async Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var urls = await connection.QueryAsync<string>(Command(
            "SELECT url FROM animal_images WHERE animal_id = @AnimalId ORDER BY sort_order, id",
            cancellationToken, new { AnimalId = animalId }));
        return urls.ToList();
    }

    public async Task<IReadOnlyDictionary<string, UsedOnAnimal>> FindUsedImagesAsync(IReadOnlySet<string> identityKeys,
        Role? viewer, int? excludedAnimalId, CancellationToken cancellationToken)
    {
        if (identityKeys.Count == 0)
        {
            return new Dictionary<string, UsedOnAnimal>();
        }

        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<ImageUsageRow>(Command(
            "SELECT a.id AS AnimalId, a.common_name AS CommonName, i.url AS Url, i.openverse_id AS OpenverseId " +
            "FROM animal_images i JOIN animals a ON a.id = i.animal_id " +
            "WHERE a.status IN @Statuses AND (@ExcludedAnimalId IS NULL OR a.id <> @ExcludedAnimalId) " +
            "ORDER BY a.common_name, a.id, i.sort_order, i.id",
            cancellationToken,
            new { Statuses = AnimalVisibility.StatusesFor(viewer), ExcludedAnimalId = excludedAnimalId }));
        var usages = new Dictionary<string, UsedOnAnimal>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            foreach (var key in AnimalImageIdentity.Keys(row.Url, row.OpenverseId))
            {
                if (identityKeys.Contains(key))
                {
                    usages.TryAdd(key, new UsedOnAnimal(row.AnimalId, row.CommonName));
                }
            }
        }

        return usages;
    }

    public async Task<AnimalCreateResult> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
        Role submitter, CancellationToken cancellationToken)
    {
        var status = submitter == Role.Admin ? AnimalStatus.Approved : AnimalStatus.Pending;
        var submittedBy = submitter == Role.Admin ? "admin" : "tester";
        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var duplicate = await FindScientificNameDuplicateAsync(connection, transaction, request.ScientificName,
            cancellationToken);
        if (duplicate is not null)
        {
            await transaction.RollbackAsync();
            return new AnimalCreateResult(AnimalCreateStatus.DuplicateScientificName, null, duplicate);
        }

        int id;
        try
        {
            id = await connection.ExecuteScalarAsync<int>(Command(
                """
            INSERT INTO animals (
                common_name, scientific_name, family, taxonomic_class, unknown_facts,
                length_mm_min, length_mm_max, wingspan_mm_min, wingspan_mm_max, leg_span_mm_min, leg_span_mm_max,
                height_mm_min, height_mm_max,
                weight_grams_min, weight_grams_max, lifespan_months_min, lifespan_months_max,
                iucn_status, iucn_taxon_id, habitat, range_region, danger_level, activity_pattern, skittishness,
                handling_ok, range_kind, profile, source_url,
                status, submitted_by, reviewed_at)
            VALUES (
                @CommonName, @ScientificName, @Family, @TaxonomicClass, @UnknownFactsJson,
                @LengthMmMin, @LengthMmMax, @WingspanMmMin, @WingspanMmMax, @LegSpanMmMin, @LegSpanMmMax,
                @HeightMmMin, @HeightMmMax,
                @WeightGramsMin, @WeightGramsMax, @LifespanMonthsMin, @LifespanMonthsMax,
                @IucnStatus, @IucnTaxonId, @Habitat, @RangeRegion, @DangerLevel, @ActivityPattern, @Skittishness,
                @HandlingOk, @RangeKindStorage, @Profile, @SourceUrl,
                @Status, @SubmittedBy, NULL);
            SELECT LAST_INSERT_ID();
            """,
                cancellationToken, CreateParameters(request, status, submittedBy), transaction));
        }
        catch (MySqlException exception) when (ScientificNameDuplicateMatcher.IsNamedUniqueIndexViolation(
                   exception.Number, exception.Message, ScientificNameUniqueIndex))
        {
            await transaction.RollbackAsync();
            var concurrentDuplicate = await FindScientificNameDuplicateAsync(connection, null, request.ScientificName,
                cancellationToken);
            if (concurrentDuplicate is null)
            {
                throw;
            }

            return new AnimalCreateResult(AnimalCreateStatus.DuplicateScientificName, null, concurrentDuplicate);
        }

        await InsertImagesAsync(connection, transaction, id, images, cancellationToken);
        await InsertHabitatTypesAsync(connection, transaction, id, request.HabitatTypes, cancellationToken);
        await InsertRangeAreasAsync(connection, transaction, id, request.RangeAreas, cancellationToken);
        if (request.FactSources is not null)
        {
            await ReplaceFactSourcesAsync(connection, transaction, id, request.FactSources, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new AnimalCreateResult(AnimalCreateStatus.Created,
            (await GetByIdAsync(id, Role.Admin, cancellationToken))!);
    }

    public async Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request,
        IReadOnlyList<AnimalImage> images, Role editor, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var existingAnimal = await connection.QuerySingleOrDefaultAsync<Animal>(Command(
            "SELECT id, scientific_name AS ScientificName, status, " +
            "length_mm_min AS LengthMmMin, length_mm_max AS LengthMmMax, " +
            "height_mm_min AS HeightMmMin, height_mm_max AS HeightMmMax, " +
            "weight_grams_min AS WeightGramsMin, weight_grams_max AS WeightGramsMax, " +
            "lifespan_months_min AS LifespanMonthsMin, lifespan_months_max AS LifespanMonthsMax, " +
            "wingspan_mm_min AS WingspanMmMin, wingspan_mm_max AS WingspanMmMax, " +
            "leg_span_mm_min AS LegSpanMmMin, leg_span_mm_max AS LegSpanMmMax " +
            "FROM animals WHERE id = @Id FOR UPDATE",
            cancellationToken, new { Id = id }, transaction));
        if (existingAnimal is null)
        {
            await transaction.RollbackAsync();
            return new AnimalWriteResult(AnimalWriteStatus.NotFound, null);
        }

        if (editor == Role.Tester && existingAnimal.Status != AnimalStatus.Pending)
        {
            await transaction.RollbackAsync();
            return new AnimalWriteResult(AnimalWriteStatus.Forbidden, null);
        }

        var storedImages = await connection.QueryAsync<AnimalImage>(Command(
            "SELECT id, url, license_name, license_url, openverse_id FROM animal_images " +
            "WHERE animal_id = @Id FOR UPDATE",
            cancellationToken, new { Id = id }, transaction));
        var storedImagesById = storedImages.ToDictionary(image => image.Id);
        if (images.Any(image => image.Id != 0
                                && (!storedImagesById.TryGetValue(image.Id, out var storedImage)
                                    || !AnimalImageIdentity.Matches(image.Url, storedImage.Url))))
        {
            await transaction.RollbackAsync();
            return new AnimalWriteResult(AnimalWriteStatus.PhotosChanged, null);
        }

        if (!string.Equals(existingAnimal.ScientificName?.Trim(), request.ScientificName?.Trim(),
                StringComparison.OrdinalIgnoreCase))
        {
            var duplicate = await FindScientificNameDuplicateAsync(connection, transaction, request.ScientificName,
                cancellationToken, id);
            if (duplicate is not null)
            {
                await transaction.RollbackAsync();
                return new AnimalWriteResult(AnimalWriteStatus.DuplicateScientificName, null, duplicate);
            }
        }

        foreach (var image in images.Where(image => image.Id != 0))
        {
            var storedImage = storedImagesById[image.Id];
            var selectedLicense = LicenseCatalog.Pickable.FirstOrDefault(entry =>
                string.Equals(entry.Name, image.LicenseName, StringComparison.OrdinalIgnoreCase));
            if (selectedLicense is not null)
            {
                image.LicenseName = selectedLicense.Name;
                image.LicenseUrl = selectedLicense.Url;
            }
            else
            {
                image.LicenseName = storedImage.LicenseName;
                image.LicenseUrl = storedImage.LicenseUrl;
            }

            image.OpenverseId = storedImage.OpenverseId;
        }

        var parameters = ToParameters(request);
        parameters.Add("Id", id);
        await connection.ExecuteAsync(Command(ClearIucnProvenanceSql, cancellationToken, parameters, transaction));
        try
        {
            await connection.ExecuteAsync(Command(
                """
            UPDATE animals SET
                common_name = @CommonName,
                scientific_name = @ScientificName,
                family = @Family,
                taxonomic_class = @TaxonomicClass,
                length_mm_min = @LengthMmMin,
                length_mm_max = @LengthMmMax,
                wingspan_mm_min = @WingspanMmMin,
                wingspan_mm_max = @WingspanMmMax,
                leg_span_mm_min = @LegSpanMmMin,
                leg_span_mm_max = @LegSpanMmMax,
                height_mm_min = @HeightMmMin,
                height_mm_max = @HeightMmMax,
                weight_grams_min = @WeightGramsMin,
                weight_grams_max = @WeightGramsMax,
                lifespan_months_min = @LifespanMonthsMin,
                lifespan_months_max = @LifespanMonthsMax,
                iucn_status = @IucnStatus,
                iucn_taxon_id = @IucnTaxonId,
                unknown_facts = @UnknownFactsJson,
                habitat = COALESCE(@Habitat, habitat),
                range_region = @RangeRegion,
                danger_level = @DangerLevel,
                activity_pattern = @ActivityPattern,
                skittishness = @Skittishness,
                handling_ok = @HandlingOk,
                range_kind = @RangeKindStorage,
                profile = @Profile,
                source_url = @SourceUrl
            WHERE id = @Id;
            """,
                cancellationToken, parameters, transaction));
        }
        catch (MySqlException exception) when (ScientificNameDuplicateMatcher.IsNamedUniqueIndexViolation(
                   exception.Number, exception.Message, ScientificNameUniqueIndex))
        {
            await transaction.RollbackAsync();
            var concurrentDuplicate = await FindScientificNameDuplicateAsync(connection, null, request.ScientificName,
                cancellationToken, id);
            if (concurrentDuplicate is null)
            {
                throw;
            }

            return new AnimalWriteResult(AnimalWriteStatus.DuplicateScientificName, null, concurrentDuplicate);
        }

        await connection.ExecuteAsync(Command(
            "DELETE FROM animal_images WHERE animal_id = @Id",
            cancellationToken, new { Id = id }, transaction));
        await InsertImagesAsync(connection, transaction, id, images, cancellationToken);
        await connection.ExecuteAsync(Command(
            "DELETE FROM animal_habitat_types WHERE animal_id = @Id",
            cancellationToken, new { Id = id }, transaction));
        await InsertHabitatTypesAsync(connection, transaction, id, request.HabitatTypes, cancellationToken);
        await connection.ExecuteAsync(Command(
            "DELETE FROM animal_range_areas WHERE animal_id = @Id",
            cancellationToken, new { Id = id }, transaction));
        await InsertRangeAreasAsync(connection, transaction, id, request.RangeAreas, cancellationToken);
        if (request.FactSources is not null)
        {
            var factSources = request.FactSources.ToList();
            var hasRangeSource = factSources.Any(source =>
                source.Fact.Equals("range", StringComparison.OrdinalIgnoreCase));
            if (!hasRangeSource && !AnimalFactSourceUpdateSemantics.FindInvalidatedFacts(["range"], existingAnimal,
                    request).Contains("range", StringComparer.OrdinalIgnoreCase))
            {
                var existingRangeSource = await connection.QuerySingleOrDefaultAsync<AnimalFactSource>(Command(
                    "SELECT fact AS Fact, source_kind AS SourceKind, dataset_key AS DatasetKey, " +
                    "label AS Label, source_url AS SourceUrl, detail AS Detail FROM animal_fact_sources " +
                    "WHERE animal_id = @AnimalId AND fact = 'range' FOR UPDATE",
                    cancellationToken, new { AnimalId = id }, transaction));
                if (existingRangeSource is not null)
                {
                    factSources.Add(existingRangeSource);
                }
            }

            await ReplaceFactSourcesAsync(connection, transaction, id, factSources, cancellationToken);
        }
        else
        {
            await RemoveObsoleteFactSourcesAsync(connection, transaction, id, request, existingAnimal,
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new AnimalWriteResult(
            AnimalWriteStatus.Updated,
            await GetByIdAsync(id, Role.Admin, cancellationToken));
    }

    public async Task<IReadOnlyList<Animal>> GetPendingAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<Animal>(Command(
            $"{SelectAnimals} WHERE a.status = @Status ORDER BY a.created_at, a.id",
            cancellationToken, new { Status = AnimalStatus.Pending }));
        var animals = rows.ToList();
        await LoadHabitatTypesAsync(connection, animals, cancellationToken);
        await LoadRangeAreasAsync(connection, animals, cancellationToken);
        SetThumbnails(animals);
        return animals;
    }

    public async Task<PagedResult<Animal>> GetPendingPageAsync(int page, int pageSize,
        CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var totalCount = await connection.ExecuteScalarAsync<long>(Command(PendingAnimalCountSql, cancellationToken,
            new { Status = AnimalStatus.Pending }));
        var rows = await connection.QueryAsync<Animal>(Command(PendingAnimalPageSql, cancellationToken,
            new { Status = AnimalStatus.Pending, PageSize = pageSize, Offset = Offset(page, pageSize) }));
        var animals = rows.ToList();
        await LoadHabitatTypesAsync(connection, animals, cancellationToken);
        await LoadRangeAreasAsync(connection, animals, cancellationToken);
        SetThumbnails(animals);
        return PagedResult<Animal>.Create(animals, page, pageSize, totalCount);
    }


    public async Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var affected = await connection.ExecuteAsync(Command(
            pendingTesterOnly
                ? "DELETE FROM animals WHERE id = @Id AND status = 'pending' AND submitted_by = 'tester'"
                : "DELETE FROM animals WHERE id = @Id",
            cancellationToken, new { Id = id }));
        if (affected > 0)
        {
            return new AnimalDeleteResult(AnimalDeleteStatus.Deleted);
        }

        if (!pendingTesterOnly)
        {
            return new AnimalDeleteResult(AnimalDeleteStatus.NotFound);
        }

        var exists = await connection.ExecuteScalarAsync<int>(Command(
            "SELECT COUNT(*) FROM animals WHERE id = @Id",
            cancellationToken, new { Id = id }));
        return new AnimalDeleteResult(exists == 0 ? AnimalDeleteStatus.NotFound : AnimalDeleteStatus.Forbidden);
    }

    public async Task<AnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var affected = await connection.ExecuteAsync(Command(
            "UPDATE animals SET status = 'approved', reviewed_at = CURRENT_TIMESTAMP, review_note = NULL WHERE id = @Id AND status = 'pending'",
            cancellationToken, new { Id = id }));
        return await GetReviewResultAsync(connection, id, affected, cancellationToken);
    }

    public async Task<AnimalReviewResult> RejectAsync(int id, string? note, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var trimmedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var affected = await connection.ExecuteAsync(Command(
            "UPDATE animals SET status = 'rejected', reviewed_at = CURRENT_TIMESTAMP, review_note = @Note WHERE id = @Id AND status = 'pending'",
            cancellationToken, new { Id = id, Note = trimmedNote }));
        return await GetReviewResultAsync(connection, id, affected, cancellationToken);
    }

    public async Task<IReadOnlyList<HabitatTypeReviewAnimal>> GetHabitatReviewAnimalsAsync(
        CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<HabitatTypeReviewRow>(Command(
            "SELECT a.id AS Id, a.common_name AS CommonName, a.scientific_name AS ScientificName, " +
            "a.habitat AS Habitat, h.habitat_type AS HabitatType, h.sort_order AS SortOrder " +
            "FROM animals a LEFT JOIN animal_habitat_types h ON h.animal_id = a.id " +
            "WHERE a.habitat IS NOT NULL AND TRIM(a.habitat) <> '' " +
            "ORDER BY a.id, h.sort_order, h.habitat_type", cancellationToken));

        return rows.GroupBy(row => row.Id).Select(group =>
        {
            var animal = group.First();
            return new HabitatTypeReviewAnimal
            {
                Id = animal.Id,
                CommonName = animal.CommonName,
                ScientificName = animal.ScientificName,
                Habitat = animal.Habitat,
                HabitatTypes = group.Where(row => row.HabitatType is not null)
                    .Select(row => row.HabitatType!)
                    .ToList()
            };
        }).ToList();
    }

    public async Task<HabitatTypeAppendResult> AppendHabitatTypesAsync(int animalId,
        IReadOnlyList<string> habitatTypes, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var foundId = await connection.QuerySingleOrDefaultAsync<int?>(Command(
            "SELECT id FROM animals WHERE id = @Id FOR UPDATE",
            cancellationToken, new { Id = animalId }, transaction));
        if (foundId is null)
        {
            await transaction.RollbackAsync();
            return new HabitatTypeAppendResult(HabitatTypeAppendStatus.NotFound, []);
        }

        var existing = (await connection.QueryAsync<HabitatTypeAppendRow>(Command(
            "SELECT habitat_type AS HabitatType, sort_order AS SortOrder FROM animal_habitat_types " +
            "WHERE animal_id = @AnimalId ORDER BY sort_order, habitat_type",
            cancellationToken, new { AnimalId = animalId }, transaction))).ToList();
        var existingTypes = existing.Select(row => row.HabitatType).ToList();
        if (habitatTypes.Count == 0
            || habitatTypes.Any(habitatType => !HabitatTypeCatalog.IsAllowed(habitatType))
            || habitatTypes.Distinct(StringComparer.Ordinal).Count() != habitatTypes.Count
            || habitatTypes.Any(existingTypes.Contains))
        {
            await transaction.RollbackAsync();
            return new HabitatTypeAppendResult(HabitatTypeAppendStatus.Conflict, existingTypes,
                "Habitat types must be valid, unique additions.");
        }

        if (existing.Count + habitatTypes.Count > HabitatTypeCatalog.MaxPerAnimal)
        {
            await transaction.RollbackAsync();
            return new HabitatTypeAppendResult(HabitatTypeAppendStatus.Conflict, existingTypes,
                $"No more than {HabitatTypeCatalog.MaxPerAnimal} habitat types are allowed.");
        }

        var sortOrder = existing.Count == 0 ? 0 : existing.Max(row => row.SortOrder) + 1;
        foreach (var habitatType in habitatTypes)
        {
            await connection.ExecuteAsync(Command(
                "INSERT INTO animal_habitat_types (animal_id, habitat_type, sort_order) " +
                "VALUES (@AnimalId, @HabitatType, @SortOrder)",
                cancellationToken, new { AnimalId = animalId, HabitatType = habitatType, SortOrder = sortOrder++ },
                transaction));
        }

        await transaction.CommitAsync(cancellationToken);
        return new HabitatTypeAppendResult(HabitatTypeAppendStatus.Added, existingTypes.Concat(habitatTypes).ToList());
    }

    private static async Task<ScientificNameDuplicate?> FindScientificNameDuplicateAsync(MySqlConnection connection,
        MySqlTransaction? transaction, string? scientificName, CancellationToken cancellationToken,
        int? excludedAnimalId = null)
    {
        if (string.IsNullOrWhiteSpace(scientificName))
        {
            return null;
        }

        var matches = await connection.QueryAsync<ScientificNameDuplicate>(Command(FindScientificNameDuplicateSql,
            cancellationToken,
            new { ScientificName = scientificName.Trim(), ExcludedAnimalId = excludedAnimalId }, transaction));
        return matches.FirstOrDefault();
    }

    private static CommandDefinition Command(string sql, CancellationToken cancellationToken,
        object? parameters = null, MySqlTransaction? transaction = null) =>
        new(sql, parameters, transaction, cancellationToken: cancellationToken);

    private static long Offset(int page, int pageSize) => ((long)page - 1) * pageSize;

    private void SetThumbnails(IEnumerable<Animal> animals)
    {
        foreach (var animal in animals)
        {
            SetThumbnail(animal);
        }
    }

    private void SetThumbnail(Animal animal)
    {
        animal.Thumbnail = MediaPresentationFactory.Create(
            animal.ThumbnailContentHash, animal.ThumbnailVariantWidths, animal.ThumbnailWidth, animal.ThumbnailHeight,
            _mediaStorage);
    }

    private static async Task<AnimalReviewResult> GetReviewResultAsync(MySqlConnection connection, int id, int affected,
        CancellationToken cancellationToken)
    {
        if (affected > 0)
        {
            return new AnimalReviewResult(AnimalReviewStatus.Done);
        }

        var status = await connection.QuerySingleOrDefaultAsync<string>(Command(
            "SELECT status FROM animals WHERE id = @Id",
            cancellationToken, new { Id = id }));
        return new AnimalReviewResult(status is null ? AnimalReviewStatus.NotFound : AnimalReviewStatus.NotPending);
    }


    internal static DynamicParameters ToParameters(CreateAnimalRequest request)
    {
        var parameters = new DynamicParameters();
        parameters.Add("CommonName", request.CommonName);
        parameters.Add("ScientificName", string.IsNullOrWhiteSpace(request.ScientificName)
            ? null
            : request.ScientificName.Trim());
        parameters.Add("Family", request.Family);
        parameters.Add("TaxonomicClass", request.TaxonomicClass);
        parameters.Add("LengthMmMin", request.LengthMmMin);
        parameters.Add("LengthMmMax", request.LengthMmMax);
        parameters.Add("WingspanMmMin", request.WingspanMmMin);
        parameters.Add("WingspanMmMax", request.WingspanMmMax);
        parameters.Add("LegSpanMmMin", request.LegSpanMmMin);
        parameters.Add("LegSpanMmMax", request.LegSpanMmMax);
        parameters.Add("HeightMmMin", request.HeightMmMin);
        parameters.Add("HeightMmMax", request.HeightMmMax);
        parameters.Add("WeightGramsMin", request.WeightGramsMin);
        parameters.Add("WeightGramsMax", request.WeightGramsMax);
        parameters.Add("LifespanMonthsMin", request.LifespanMonthsMin);
        parameters.Add("LifespanMonthsMax", request.LifespanMonthsMax);
        parameters.Add("IucnStatus", request.IucnStatus);
        parameters.Add("IucnTaxonId", request.IucnTaxonId);
        parameters.Add("UnknownFactsJson", request.UnknownFacts is { Count: > 0 }
            ? JsonSerializer.Serialize(request.UnknownFacts)
            : null);
        parameters.Add("Habitat", request.Habitat);
        parameters.Add("RangeRegion", request.RangeRegion);
        parameters.Add("DangerLevel", request.DangerLevel);
        parameters.Add("ActivityPattern", request.ActivityPattern);
        parameters.Add("Skittishness", request.Skittishness);
        parameters.Add("HandlingOk", request.HandlingOk);
        var rangeKind = request.RangeKind ?? (string.IsNullOrWhiteSpace(request.RangeRegion)
            ? null
            : RangeKindCatalog.FoundIn);
        parameters.Add("RangeKindStorage", RangeKindCatalog.ToStorage(rangeKind));
        parameters.Add("Profile", request.Profile);
        parameters.Add("SourceUrl", request.SourceUrl);
        return parameters;
    }

    private static DynamicParameters CreateParameters(CreateAnimalRequest request, string status, string submittedBy)
    {
        var parameters = ToParameters(request);
        parameters.Add("Status", status);
        parameters.Add("SubmittedBy", submittedBy);
        return parameters;
    }

    private static async Task InsertImagesAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        int animalId,
        IEnumerable<AnimalImage> images,
        CancellationToken cancellationToken)
    {
        var sortOrder = 0;
        foreach (var image in images)
        {
            await connection.ExecuteAsync(Command(
                """
                INSERT INTO animal_images (
                    animal_id, kind, url, caption, attribution, source_page_url, license_name, license_url,
                    openverse_id, focus_x, focus_y, sort_order)
                VALUES (
                    @AnimalId, @Kind, @Url, @Caption, @Attribution, @SourcePageUrl, @LicenseName, @LicenseUrl,
                    @OpenverseId, @FocusX, @FocusY, @SortOrder);
                """,
                cancellationToken, new
                {
                    AnimalId = animalId, image.Kind, Url = AnimalImageIdentity.Normalize(image.Url), image.Caption,
                    image.Attribution, image.SourcePageUrl, image.LicenseName, image.LicenseUrl,
                    image.OpenverseId, image.FocusX, image.FocusY,
                    SortOrder = sortOrder++
                }, transaction: transaction));
        }
    }

    private static async Task LoadFactSourcesAsync(MySqlConnection connection, Animal animal,
        CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<AnimalFactSource>(Command(
            "SELECT fs.fact AS Fact, fs.source_kind AS SourceKind, fs.dataset_key AS DatasetKey, " +
            "fs.label AS Label, fs.source_url AS SourceUrl, fs.detail AS Detail, " +
            "d.licence_name AS LicenceName, d.licence_url AS LicenceUrl, d.citation AS Citation, " +
            "d.non_commercial_only AS NonCommercialOnly FROM animal_fact_sources fs " +
            "LEFT JOIN trait_dataset d ON d.dataset_key = fs.dataset_key WHERE fs.animal_id = @AnimalId " +
            "ORDER BY fs.fact",
            cancellationToken, new { AnimalId = animal.Id }));
        animal.FactSources = rows.AsList();
    }

    private static async Task ReplaceFactSourcesAsync(MySqlConnection connection, MySqlTransaction transaction,
        int animalId, IEnumerable<AnimalFactSource> factSources, CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(Command("DELETE FROM animal_fact_sources WHERE animal_id = @AnimalId",
            cancellationToken, new { AnimalId = animalId }, transaction));
        foreach (var source in factSources)
        {
            await connection.ExecuteAsync(Command(
                "INSERT INTO animal_fact_sources (animal_id, fact, source_kind, dataset_key, label, source_url, detail) " +
                "VALUES (@AnimalId, @Fact, @SourceKind, @DatasetKey, @Label, @SourceUrl, @Detail)",
                cancellationToken, new
                {
                    AnimalId = animalId,
                    source.Fact,
                    source.SourceKind,
                    source.DatasetKey,
                    source.Label,
                    source.SourceUrl,
                    source.Detail
                }, transaction));
        }
    }

    private static async Task RemoveObsoleteFactSourcesAsync(MySqlConnection connection, MySqlTransaction transaction,
        int animalId, CreateAnimalRequest request, Animal existingAnimal, CancellationToken cancellationToken)
    {
        var storedFacts = await connection.QueryAsync<string>(Command(
            "SELECT fact FROM animal_fact_sources WHERE animal_id = @AnimalId FOR UPDATE",
            cancellationToken, new { AnimalId = animalId }, transaction));
        foreach (var fact in AnimalFactSourceUpdateSemantics.FindInvalidatedFacts(storedFacts, existingAnimal,
                     request))
        {
            await connection.ExecuteAsync(Command(
                "DELETE FROM animal_fact_sources WHERE animal_id = @AnimalId AND fact = @Fact",
                cancellationToken, new { AnimalId = animalId, Fact = fact }, transaction));
        }
    }

    internal static IReadOnlyDictionary<int, List<string>> GroupHabitatTypes(
        IEnumerable<int> animalIds,
        IEnumerable<AnimalHabitatTypeRow> rows)
    {
        var habitatTypesByAnimal = animalIds.Distinct().ToDictionary(id => id, _ => new List<string>());
        foreach (var row in rows.OrderBy(row => row.AnimalId)
                     .ThenBy(row => row.SortOrder)
                     .ThenBy(row => row.HabitatType, StringComparer.Ordinal))
        {
            if (habitatTypesByAnimal.TryGetValue(row.AnimalId, out var habitatTypes))
            {
                habitatTypes.Add(row.HabitatType);
            }
        }

        return habitatTypesByAnimal;
    }

    internal static IReadOnlyList<AnimalHabitatTypeRow> BuildHabitatTypeRows(
        int animalId,
        IReadOnlyList<string> habitatTypes)
    {
        return habitatTypes.Select((habitatType, sortOrder) => new AnimalHabitatTypeRow
            {
                AnimalId = animalId,
                HabitatType = habitatType,
                SortOrder = sortOrder
            })
            .ToList();
    }

    private static async Task LoadHabitatTypesAsync(MySqlConnection connection, IReadOnlyList<Animal> animals,
        CancellationToken cancellationToken)
    {
        if (animals.Count == 0)
        {
            return;
        }

        var rows = await connection.QueryAsync<AnimalHabitatTypeRow>(Command(
            "SELECT animal_id AS AnimalId, habitat_type AS HabitatType, sort_order AS SortOrder " +
            "FROM animal_habitat_types WHERE animal_id IN @Ids ORDER BY animal_id, sort_order, habitat_type",
            cancellationToken, new { Ids = animals.Select(animal => animal.Id).ToArray() }));
        var habitatTypesByAnimal = GroupHabitatTypes(animals.Select(animal => animal.Id), rows);
        foreach (var animal in animals)
        {
            animal.HabitatTypes = habitatTypesByAnimal[animal.Id];
        }
    }

    private static async Task InsertHabitatTypesAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        int animalId,
        IReadOnlyList<string> habitatTypes,
        CancellationToken cancellationToken)
    {
        foreach (var row in BuildHabitatTypeRows(animalId, habitatTypes))
        {
            await connection.ExecuteAsync(Command(
                "INSERT INTO animal_habitat_types (animal_id, habitat_type, sort_order) " +
                "VALUES (@AnimalId, @HabitatType, @SortOrder)",
                cancellationToken, row, transaction));
        }
    }

    internal static IReadOnlyDictionary<int, List<string>> GroupRangeAreas(
        IEnumerable<int> animalIds,
        IEnumerable<AnimalRangeAreaRow> rows)
    {
        var areasByAnimal = animalIds.Distinct().ToDictionary(id => id, _ => new List<string>());
        foreach (var row in rows.OrderBy(row => row.AnimalId)
                     .ThenBy(row => row.SortOrder)
                     .ThenBy(row => row.Area, StringComparer.Ordinal))
        {
            if (areasByAnimal.TryGetValue(row.AnimalId, out var areas))
            {
                areas.Add(row.Area);
            }
        }

        return areasByAnimal;
    }

    internal static IReadOnlyList<AnimalRangeAreaRow> BuildRangeAreaRows(
        int animalId,
        IReadOnlyList<string> areas)
    {
        return areas.Select((area, sortOrder) => new AnimalRangeAreaRow
        {
            AnimalId = animalId,
            Area = area,
            SortOrder = sortOrder
        }).ToList();
    }

    private static async Task LoadRangeAreasAsync(MySqlConnection connection, IReadOnlyList<Animal> animals,
        CancellationToken cancellationToken)
    {
        if (animals.Count == 0)
        {
            return;
        }

        var rows = await connection.QueryAsync<AnimalRangeAreaRow>(Command(
            "SELECT animal_id AS AnimalId, area AS Area, sort_order AS SortOrder " +
            "FROM animal_range_areas WHERE animal_id IN @Ids ORDER BY animal_id, sort_order, area",
            cancellationToken, new { Ids = animals.Select(animal => animal.Id).ToArray() }));
        var areasByAnimal = GroupRangeAreas(animals.Select(animal => animal.Id), rows);
        foreach (var animal in animals)
        {
            animal.RangeAreas = areasByAnimal[animal.Id];
        }
    }

    private static async Task InsertRangeAreasAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        int animalId,
        IReadOnlyList<string> areas,
        CancellationToken cancellationToken)
    {
        foreach (var row in BuildRangeAreaRows(animalId, areas))
        {
            await connection.ExecuteAsync(Command(
                "INSERT INTO animal_range_areas (animal_id, area, sort_order) " +
                "VALUES (@AnimalId, @Area, @SortOrder)",
                cancellationToken, row, transaction));
        }
    }
}

internal sealed class AnimalHabitatTypeRow
{
    public int AnimalId { get; set; }
    public string HabitatType { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}

internal sealed class AnimalRangeAreaRow
{
    public int AnimalId { get; set; }
    public string Area { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}

internal sealed class ImageUsageRow
{
    public int AnimalId { get; set; }
    public string CommonName { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string? OpenverseId { get; set; }
}

internal sealed class HabitatTypeReviewRow
{
    public int Id { get; set; }
    public string CommonName { get; set; } = string.Empty;
    public string? ScientificName { get; set; }
    public string? Habitat { get; set; }
    public string? HabitatType { get; set; }
    public int? SortOrder { get; set; }
}

internal sealed class HabitatTypeAppendRow
{
    public string HabitatType { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}