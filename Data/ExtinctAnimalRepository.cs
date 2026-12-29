using System.Text.Json;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;
using Dapper;
using MySqlConnector;

namespace AnimalDatabase.Api.Data;

public class ExtinctAnimalRepository : IExtinctAnimalRepository
{
    internal const string ScientificNameUniqueIndex = "uq_extinct_animals_scientific_name_normalized";

    internal const string FindScientificNameDuplicateSql =
        "SELECT id AS Id, common_name AS CommonName, scientific_name AS ScientificName, status AS Status " +
        "FROM extinct_animals WHERE scientific_name_normalized = LOWER(TRIM(@ScientificName)) COLLATE utf8mb4_bin " +
        "AND (@ExcludedId IS NULL OR id <> @ExcludedId) " +
        "ORDER BY CASE WHEN status = 'approved' THEN 0 ELSE 1 END, id LIMIT 1";
    internal const string SelectExtinctAnimals =
        "SELECT d.id, d.created_at, d.updated_at, d.common_name, d.scientific_name, " +
        "d.name_meaning, d.clade, d.family, d.animal_group AS `Group`, d.period, d.period_stage, " +
        "d.lived_mya_min, d.lived_mya_max, d.diet, d.locomotion, " +
        "d.length_mm_min, d.length_mm_max, d.height_mm_min, d.height_mm_max, " +
        "d.weight_grams_min, d.weight_grams_max, d.wingspan_mm_min, d.wingspan_mm_max, " +
        "d.fossil_region, d.discovered_year, d.extinct_year, d.named_by, " +
        "d.unknown_facts AS unknown_facts_json, d.profile, d.source_url, " +
        "d.status, d.submitted_by, d.reviewed_at, d.review_note, " +
        "ti.url AS thumbnail_url, ti.focus_x AS thumbnail_focus_x, ti.focus_y AS thumbnail_focus_y, " +
        "tm.content_hash AS thumbnail_content_hash, tm.variant_widths AS thumbnail_variant_widths, " +
        "tm.width AS thumbnail_width, tm.height AS thumbnail_height " +
        "FROM extinct_animals d " +
        "LEFT JOIN extinct_animal_images ti ON ti.id = (SELECT i.id FROM extinct_animal_images i " +
        "WHERE i.extinct_animal_id = d.id ORDER BY i.sort_order, i.id LIMIT 1) " +
        "LEFT JOIN image_media tm ON tm.source_url = ti.url COLLATE utf8mb4_bin AND tm.status = 'ready'";

    internal const string ListSql =
        SelectExtinctAnimals + " WHERE d.status IN @Statuses" +
        " AND (@Period IS NULL OR d.period = @Period)" +
        " AND (@Diet IS NULL OR d.diet = @Diet)" +
        " AND (@Group IS NULL OR d.animal_group = @Group)" +
        " ORDER BY d.common_name, d.id";

    internal const string ListCountSql =
        "SELECT COUNT(*) FROM extinct_animals d WHERE d.status IN @Statuses" +
        " AND (@Period IS NULL OR d.period = @Period)" +
        " AND (@Diet IS NULL OR d.diet = @Diet)" +
        " AND (@Group IS NULL OR d.animal_group = @Group)";
    internal const string PageSql = ListSql + " LIMIT @PageSize OFFSET @Offset";
    internal const string PendingCountSql = "SELECT COUNT(*) FROM extinct_animals WHERE status = @Status";
    internal const string PendingPageSql =
        SelectExtinctAnimals + " WHERE d.status = @Status ORDER BY d.created_at, d.id LIMIT @PageSize OFFSET @Offset";

    private readonly string _connectionString;
    private readonly IMediaStorage _mediaStorage;

    public ExtinctAnimalRepository(IConfiguration configuration, IMediaStorage mediaStorage)
    {
        _connectionString = configuration.GetConnectionString("AnimalDatabase")
                            ?? throw new InvalidOperationException("Connection string 'AnimalDatabase' not found.");
        _mediaStorage = mediaStorage;
    }

    public async Task<IReadOnlyList<ExtinctAnimal>> GetAllAsync(Role? viewer, string? period, string? diet,
        string? group, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<ExtinctAnimal>(Command(ListSql, cancellationToken,
            new { Statuses = AnimalVisibility.StatusesFor(viewer), Period = period, Diet = diet, Group = group }));
        var dinosaurs = rows.ToList();
        await LoadFossilAreasAsync(connection, dinosaurs, cancellationToken);
        SetThumbnails(dinosaurs);
        return dinosaurs;
    }

    public async Task<PagedResult<ExtinctAnimal>> GetPageAsync(Role? viewer, string? period, string? diet,
        string? group, int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var parameters = new
        {
            Statuses = AnimalVisibility.StatusesFor(viewer),
            Period = period,
            Diet = diet,
            Group = group
        };
        var totalCount = await connection.ExecuteScalarAsync<long>(Command(ListCountSql, cancellationToken,
            parameters));
        var rows = await connection.QueryAsync<ExtinctAnimal>(Command(PageSql, cancellationToken,
            new
            {
                parameters.Statuses,
                parameters.Period,
                parameters.Diet,
                parameters.Group,
                PageSize = pageSize,
                Offset = Offset(page, pageSize)
            }));
        var dinosaurs = rows.ToList();
        await LoadFossilAreasAsync(connection, dinosaurs, cancellationToken);
        SetThumbnails(dinosaurs);
        return PagedResult<ExtinctAnimal>.Create(dinosaurs, page, pageSize, totalCount);
    }

    public async Task<ExtinctAnimal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var dinosaur = await connection.QuerySingleOrDefaultAsync<ExtinctAnimal>(Command(
            $"{SelectExtinctAnimals} WHERE d.id = @Id AND d.status IN @Statuses",
            cancellationToken, new { Id = id, Statuses = AnimalVisibility.StatusesFor(viewer) }));
        if (dinosaur is null)
        {
            return null;
        }

        await LoadFossilAreasAsync(connection, [dinosaur], cancellationToken);
        await LoadFactSourcesAsync(connection, dinosaur, cancellationToken);
        SetThumbnail(dinosaur);
        return dinosaur;
    }

    public async Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var count = await connection.ExecuteScalarAsync<int>(Command(
            "SELECT COUNT(*) FROM extinct_animals WHERE id = @Id AND status IN @Statuses",
            cancellationToken, new { Id = id, Statuses = AnimalVisibility.StatusesFor(viewer) }));
        return count > 0;
    }

    public async Task<IReadOnlyList<ExtinctAnimalImage>> GetImagesByExtinctAnimalIdAsync(int dinosaurId, Role? viewer,
        CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<ExtinctAnimalImage>(Command(
            "SELECT i.*, m.content_hash AS media_content_hash, m.variant_widths AS media_variant_widths, " +
            "m.width AS media_width, m.height AS media_height FROM extinct_animal_images i " +
            "JOIN extinct_animals d ON d.id = i.extinct_animal_id " +
            "LEFT JOIN image_media m ON m.source_url = i.url COLLATE utf8mb4_bin AND m.status = 'ready' " +
            "WHERE i.extinct_animal_id = @ExtinctAnimalId AND d.status IN @Statuses ORDER BY i.sort_order, i.id",
            cancellationToken, new { ExtinctAnimalId = dinosaurId, Statuses = AnimalVisibility.StatusesFor(viewer) }));
        var images = rows.ToList();
        foreach (var image in images)
        {
            image.Media = MediaPresentationFactory.Create(image.MediaContentHash, image.MediaVariantWidths,
                image.MediaWidth, image.MediaHeight, _mediaStorage);
        }

        return images;
    }

    public async Task<ExtinctAnimalCreateResult> CreateAsync(CreateExtinctAnimalRequest request,
        IReadOnlyList<AnimalImage> images, Role submitter, CancellationToken cancellationToken)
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
            return new ExtinctAnimalCreateResult(ExtinctAnimalCreateStatus.DuplicateScientificName, null, duplicate);
        }

        int id;
        try
        {
            id = await connection.ExecuteScalarAsync<int>(Command(
                """
            INSERT INTO extinct_animals (
                common_name, scientific_name, name_meaning, clade, family, animal_group, period, period_stage,
                lived_mya_min, lived_mya_max, diet, locomotion,
                length_mm_min, length_mm_max, height_mm_min, height_mm_max,
                weight_grams_min, weight_grams_max, wingspan_mm_min, wingspan_mm_max,
                fossil_region, discovered_year, extinct_year, named_by, unknown_facts, profile, source_url,
                status, submitted_by, reviewed_at)
            VALUES (
                @CommonName, @ScientificName, @NameMeaning, @Clade, @Family, @Group, @Period, @PeriodStage,
                @LivedMyaMin, @LivedMyaMax, @Diet, @Locomotion,
                @LengthMmMin, @LengthMmMax, @HeightMmMin, @HeightMmMax,
                @WeightGramsMin, @WeightGramsMax, @WingspanMmMin, @WingspanMmMax,
                @FossilRegion, @DiscoveredYear, @ExtinctYear, @NamedBy, @UnknownFactsJson, @Profile, @SourceUrl,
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

            return new ExtinctAnimalCreateResult(ExtinctAnimalCreateStatus.DuplicateScientificName, null,
                concurrentDuplicate);
        }

        await InsertImagesAsync(connection, transaction, id, images, cancellationToken);
        await InsertFossilAreasAsync(connection, transaction, id, request.FossilAreas, cancellationToken);
        if (request.FactSources is not null)
        {
            await ReplaceFactSourcesAsync(connection, transaction, id, request.FactSources, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new ExtinctAnimalCreateResult(ExtinctAnimalCreateStatus.Created,
            await GetByIdAsync(id, Role.Admin, cancellationToken));
    }

    public async Task<ExtinctAnimalWriteResult> UpdateAsync(int id, CreateExtinctAnimalRequest request,
        IReadOnlyList<AnimalImage> images, Role editor, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var existing = await connection.QuerySingleOrDefaultAsync<ExtinctAnimal>(Command(
            "SELECT id, scientific_name AS ScientificName, status FROM extinct_animals WHERE id = @Id FOR UPDATE",
            cancellationToken, new { Id = id }, transaction));
        if (existing is null)
        {
            await transaction.RollbackAsync();
            return new ExtinctAnimalWriteResult(ExtinctAnimalWriteStatus.NotFound, null);
        }

        if (editor == Role.Tester && existing.Status != AnimalStatus.Pending)
        {
            await transaction.RollbackAsync();
            return new ExtinctAnimalWriteResult(ExtinctAnimalWriteStatus.Forbidden, null);
        }

        var storedImages = await connection.QueryAsync<ExtinctAnimalImage>(Command(
            "SELECT id, url, license_name, license_url, openverse_id FROM extinct_animal_images " +
            "WHERE extinct_animal_id = @Id FOR UPDATE",
            cancellationToken, new { Id = id }, transaction));
        var storedImagesById = storedImages.ToDictionary(image => image.Id);
        if (images.Any(image => image.Id != 0
                                && (!storedImagesById.TryGetValue(image.Id, out var storedImage)
                                    || !AnimalImageIdentity.Matches(image.Url, storedImage.Url))))
        {
            await transaction.RollbackAsync();
            return new ExtinctAnimalWriteResult(ExtinctAnimalWriteStatus.PhotosChanged, null);
        }

        if (!string.Equals(existing.ScientificName?.Trim(), request.ScientificName?.Trim(),
                StringComparison.OrdinalIgnoreCase))
        {
            var duplicate = await FindScientificNameDuplicateAsync(connection, transaction, request.ScientificName,
                cancellationToken, id);
            if (duplicate is not null)
            {
                await transaction.RollbackAsync();
                return new ExtinctAnimalWriteResult(ExtinctAnimalWriteStatus.DuplicateScientificName, null, duplicate);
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
        try
        {
            await connection.ExecuteAsync(Command(
                """
            UPDATE extinct_animals SET
                common_name = @CommonName,
                scientific_name = @ScientificName,
                name_meaning = @NameMeaning,
                clade = @Clade,
                family = @Family,
                animal_group = @Group,
                period = @Period,
                period_stage = @PeriodStage,
                lived_mya_min = @LivedMyaMin,
                lived_mya_max = @LivedMyaMax,
                diet = @Diet,
                locomotion = @Locomotion,
                length_mm_min = @LengthMmMin,
                length_mm_max = @LengthMmMax,
                height_mm_min = @HeightMmMin,
                height_mm_max = @HeightMmMax,
                weight_grams_min = @WeightGramsMin,
                weight_grams_max = @WeightGramsMax,
                wingspan_mm_min = @WingspanMmMin,
                wingspan_mm_max = @WingspanMmMax,
                fossil_region = @FossilRegion,
                discovered_year = @DiscoveredYear,
                extinct_year = @ExtinctYear,
                named_by = @NamedBy,
                unknown_facts = @UnknownFactsJson,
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

            return new ExtinctAnimalWriteResult(ExtinctAnimalWriteStatus.DuplicateScientificName, null,
                concurrentDuplicate);
        }

        await connection.ExecuteAsync(Command("DELETE FROM extinct_animal_images WHERE extinct_animal_id = @Id",
            cancellationToken, new { Id = id }, transaction));
        await InsertImagesAsync(connection, transaction, id, images, cancellationToken);
        await connection.ExecuteAsync(Command("DELETE FROM extinct_animal_fossil_areas WHERE extinct_animal_id = @Id",
            cancellationToken, new { Id = id }, transaction));
        await InsertFossilAreasAsync(connection, transaction, id, request.FossilAreas, cancellationToken);
        if (request.FactSources is not null)
        {
            await ReplaceFactSourcesAsync(connection, transaction, id, request.FactSources, cancellationToken);
        }
        else
        {
            await RemoveObsoleteFactSourcesAsync(connection, transaction, id, request, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new ExtinctAnimalWriteResult(ExtinctAnimalWriteStatus.Updated,
            await GetByIdAsync(id, Role.Admin, cancellationToken));
    }

    public async Task<ExtinctAnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly,
        CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var affected = await connection.ExecuteAsync(Command(
            pendingTesterOnly
                ? "DELETE FROM extinct_animals WHERE id = @Id AND status = 'pending' AND submitted_by = 'tester'"
                : "DELETE FROM extinct_animals WHERE id = @Id",
            cancellationToken, new { Id = id }));
        if (affected > 0)
        {
            return new ExtinctAnimalDeleteResult(ExtinctAnimalDeleteStatus.Deleted);
        }

        if (!pendingTesterOnly)
        {
            return new ExtinctAnimalDeleteResult(ExtinctAnimalDeleteStatus.NotFound);
        }

        var exists = await connection.ExecuteScalarAsync<int>(Command(
            "SELECT COUNT(*) FROM extinct_animals WHERE id = @Id",
            cancellationToken, new { Id = id }));
        return new ExtinctAnimalDeleteResult(exists == 0 ? ExtinctAnimalDeleteStatus.NotFound : ExtinctAnimalDeleteStatus.Forbidden);
    }

    public async Task<IReadOnlyList<ExtinctAnimalNameRow>> ListNamesAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<ExtinctAnimalNameRow>(Command(
            "SELECT id AS Id, common_name AS CommonName, scientific_name AS ScientificName, status AS Status " +
            "FROM extinct_animals", cancellationToken));
        return rows.AsList();
    }

    public async Task<IReadOnlyList<ExtinctAnimal>> GetPendingAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<ExtinctAnimal>(Command(
            $"{SelectExtinctAnimals} WHERE d.status = @Status ORDER BY d.created_at, d.id",
            cancellationToken, new { Status = AnimalStatus.Pending }));
        var dinosaurs = rows.ToList();
        await LoadFossilAreasAsync(connection, dinosaurs, cancellationToken);
        SetThumbnails(dinosaurs);
        return dinosaurs;
    }

    public async Task<PagedResult<ExtinctAnimal>> GetPendingPageAsync(int page, int pageSize,
        CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var totalCount = await connection.ExecuteScalarAsync<long>(Command(PendingCountSql, cancellationToken,
            new { Status = AnimalStatus.Pending }));
        var rows = await connection.QueryAsync<ExtinctAnimal>(Command(PendingPageSql, cancellationToken,
            new { Status = AnimalStatus.Pending, PageSize = pageSize, Offset = Offset(page, pageSize) }));
        var dinosaurs = rows.ToList();
        await LoadFossilAreasAsync(connection, dinosaurs, cancellationToken);
        SetThumbnails(dinosaurs);
        return PagedResult<ExtinctAnimal>.Create(dinosaurs, page, pageSize, totalCount);
    }

    public async Task<ExtinctAnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var affected = await connection.ExecuteAsync(Command(
            "UPDATE extinct_animals SET status = 'approved', reviewed_at = CURRENT_TIMESTAMP, review_note = NULL WHERE id = @Id AND status = 'pending'",
            cancellationToken, new { Id = id }));
        return await GetReviewResultAsync(connection, id, affected, cancellationToken);
    }

    public async Task<ExtinctAnimalReviewResult> RejectAsync(int id, string? note,
        CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var trimmedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var affected = await connection.ExecuteAsync(Command(
            "UPDATE extinct_animals SET status = 'rejected', reviewed_at = CURRENT_TIMESTAMP, review_note = @Note WHERE id = @Id AND status = 'pending'",
            cancellationToken, new { Id = id, Note = trimmedNote }));
        return await GetReviewResultAsync(connection, id, affected, cancellationToken);
    }

    private static async Task<ScientificNameDuplicate?> FindScientificNameDuplicateAsync(MySqlConnection connection,
        MySqlTransaction? transaction, string? scientificName, CancellationToken cancellationToken,
        int? excludedId = null)
    {
        if (string.IsNullOrWhiteSpace(scientificName))
        {
            return null;
        }

        var matches = await connection.QueryAsync<ScientificNameDuplicate>(Command(FindScientificNameDuplicateSql,
            cancellationToken, new { ScientificName = scientificName.Trim(), ExcludedId = excludedId }, transaction));
        return matches.FirstOrDefault();
    }

    private static CommandDefinition Command(string sql, CancellationToken cancellationToken,
        object? parameters = null, MySqlTransaction? transaction = null) =>
        new(sql, parameters, transaction, cancellationToken: cancellationToken);

    private static long Offset(int page, int pageSize) => ((long)page - 1) * pageSize;

    private void SetThumbnails(IEnumerable<ExtinctAnimal> dinosaurs)
    {
        foreach (var dinosaur in dinosaurs)
        {
            SetThumbnail(dinosaur);
        }
    }

    private void SetThumbnail(ExtinctAnimal dinosaur)
    {
        dinosaur.Thumbnail = MediaPresentationFactory.Create(
            dinosaur.ThumbnailContentHash, dinosaur.ThumbnailVariantWidths, dinosaur.ThumbnailWidth,
            dinosaur.ThumbnailHeight, _mediaStorage);
    }

    private static async Task<ExtinctAnimalReviewResult> GetReviewResultAsync(MySqlConnection connection, int id,
        int affected, CancellationToken cancellationToken)
    {
        if (affected > 0)
        {
            return new ExtinctAnimalReviewResult(ExtinctAnimalReviewStatus.Done);
        }

        var status = await connection.QuerySingleOrDefaultAsync<string>(Command(
            "SELECT status FROM extinct_animals WHERE id = @Id",
            cancellationToken, new { Id = id }));
        return new ExtinctAnimalReviewResult(status is null
            ? ExtinctAnimalReviewStatus.NotFound
            : ExtinctAnimalReviewStatus.NotPending);
    }

    private static DynamicParameters ToParameters(CreateExtinctAnimalRequest request)
    {
        var parameters = new DynamicParameters();
        parameters.Add("CommonName", request.CommonName.Trim());
        parameters.Add("ScientificName", string.IsNullOrWhiteSpace(request.ScientificName)
            ? null
            : request.ScientificName.Trim());
        parameters.Add("NameMeaning", BlankToNull(request.NameMeaning));
        parameters.Add("Clade", BlankToNull(request.Clade));
        parameters.Add("Family", BlankToNull(request.Family));
        parameters.Add("Group", request.Group);
        parameters.Add("Period", request.Period);
        parameters.Add("PeriodStage", BlankToNull(request.PeriodStage));
        parameters.Add("LivedMyaMin", request.LivedMyaMin);
        parameters.Add("LivedMyaMax", request.LivedMyaMax);
        parameters.Add("Diet", request.Diet);
        parameters.Add("Locomotion", request.Locomotion);
        parameters.Add("LengthMmMin", request.LengthMmMin);
        parameters.Add("LengthMmMax", request.LengthMmMax);
        parameters.Add("HeightMmMin", request.HeightMmMin);
        parameters.Add("HeightMmMax", request.HeightMmMax);
        parameters.Add("WeightGramsMin", request.WeightGramsMin);
        parameters.Add("WeightGramsMax", request.WeightGramsMax);
        parameters.Add("WingspanMmMin", request.WingspanMmMin);
        parameters.Add("WingspanMmMax", request.WingspanMmMax);
        parameters.Add("FossilRegion", BlankToNull(request.FossilRegion));
        parameters.Add("DiscoveredYear", request.DiscoveredYear);
        parameters.Add("ExtinctYear", request.ExtinctYear);
        parameters.Add("NamedBy", BlankToNull(request.NamedBy));
        parameters.Add("UnknownFactsJson", request.UnknownFacts is { Count: > 0 }
            ? JsonSerializer.Serialize(request.UnknownFacts)
            : null);
        parameters.Add("Profile", request.Profile);
        parameters.Add("SourceUrl", BlankToNull(request.SourceUrl));
        return parameters;
    }

    private static DynamicParameters CreateParameters(CreateExtinctAnimalRequest request, string status, string submittedBy)
    {
        var parameters = ToParameters(request);
        parameters.Add("Status", status);
        parameters.Add("SubmittedBy", submittedBy);
        return parameters;
    }

    private static string? BlankToNull(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static async Task InsertImagesAsync(MySqlConnection connection, MySqlTransaction transaction,
        int dinosaurId, IEnumerable<AnimalImage> images, CancellationToken cancellationToken)
    {
        var sortOrder = 0;
        foreach (var image in images)
        {
            await connection.ExecuteAsync(Command(
                """
                INSERT INTO extinct_animal_images (
                    extinct_animal_id, kind, url, caption, attribution, source_page_url, license_name, license_url,
                    openverse_id, focus_x, focus_y, sort_order)
                VALUES (
                    @ExtinctAnimalId, @Kind, @Url, @Caption, @Attribution, @SourcePageUrl, @LicenseName, @LicenseUrl,
                    @OpenverseId, @FocusX, @FocusY, @SortOrder);
                """,
                cancellationToken, new
                {
                    ExtinctAnimalId = dinosaurId,
                    image.Kind,
                    Url = AnimalImageIdentity.Normalize(image.Url),
                    image.Caption,
                    image.Attribution,
                    image.SourcePageUrl,
                    image.LicenseName,
                    image.LicenseUrl,
                    image.OpenverseId,
                    image.FocusX,
                    image.FocusY,
                    SortOrder = sortOrder++
                }, transaction: transaction));
        }
    }

    private static async Task LoadFactSourcesAsync(MySqlConnection connection, ExtinctAnimal dinosaur,
        CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<AnimalFactSource>(Command(
            "SELECT fact AS Fact, source_kind AS SourceKind, dataset_key AS DatasetKey, " +
            "label AS Label, source_url AS SourceUrl, detail AS Detail " +
            "FROM extinct_animal_fact_sources WHERE extinct_animal_id = @ExtinctAnimalId ORDER BY fact",
            cancellationToken, new { ExtinctAnimalId = dinosaur.Id }));
        dinosaur.FactSources = rows.AsList();
    }

    private static async Task ReplaceFactSourcesAsync(MySqlConnection connection, MySqlTransaction transaction,
        int dinosaurId, IEnumerable<AnimalFactSource> factSources, CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(Command(
            "DELETE FROM extinct_animal_fact_sources WHERE extinct_animal_id = @ExtinctAnimalId",
            cancellationToken, new { ExtinctAnimalId = dinosaurId }, transaction));
        foreach (var source in factSources)
        {
            await connection.ExecuteAsync(Command(
                "INSERT INTO extinct_animal_fact_sources (extinct_animal_id, fact, source_kind, dataset_key, label, source_url, detail) " +
                "VALUES (@ExtinctAnimalId, @Fact, @SourceKind, @DatasetKey, @Label, @SourceUrl, @Detail)",
                cancellationToken, new
                {
                    ExtinctAnimalId = dinosaurId,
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
        int dinosaurId, CreateExtinctAnimalRequest request, CancellationToken cancellationToken)
    {
        var storedFacts = await connection.QueryAsync<string>(Command(
            "SELECT fact FROM extinct_animal_fact_sources WHERE extinct_animal_id = @ExtinctAnimalId FOR UPDATE",
            cancellationToken, new { ExtinctAnimalId = dinosaurId }, transaction));
        foreach (var fact in storedFacts)
        {
            if (!ExtinctAnimalFactSourceValidator.HasValue(request, fact))
            {
                await connection.ExecuteAsync(Command(
                    "DELETE FROM extinct_animal_fact_sources WHERE extinct_animal_id = @ExtinctAnimalId AND fact = @Fact",
                    cancellationToken, new { ExtinctAnimalId = dinosaurId, Fact = fact }, transaction));
            }
        }
    }

    private static async Task LoadFossilAreasAsync(MySqlConnection connection, IReadOnlyList<ExtinctAnimal> dinosaurs,
        CancellationToken cancellationToken)
    {
        if (dinosaurs.Count == 0)
        {
            return;
        }

        var rows = await connection.QueryAsync<ExtinctAnimalFossilAreaRow>(Command(
            "SELECT extinct_animal_id AS ExtinctAnimalId, area AS Area, sort_order AS SortOrder " +
            "FROM extinct_animal_fossil_areas WHERE extinct_animal_id IN @Ids ORDER BY extinct_animal_id, sort_order, area",
            cancellationToken, new { Ids = dinosaurs.Select(dinosaur => dinosaur.Id).ToArray() }));
        var areasByExtinctAnimal = dinosaurs.Select(dinosaur => dinosaur.Id).Distinct()
            .ToDictionary(id => id, _ => new List<string>());
        foreach (var row in rows.OrderBy(row => row.ExtinctAnimalId).ThenBy(row => row.SortOrder)
                     .ThenBy(row => row.Area, StringComparer.Ordinal))
        {
            if (areasByExtinctAnimal.TryGetValue(row.ExtinctAnimalId, out var areas))
            {
                areas.Add(row.Area);
            }
        }

        foreach (var dinosaur in dinosaurs)
        {
            dinosaur.FossilAreas = areasByExtinctAnimal[dinosaur.Id];
        }
    }

    private static async Task InsertFossilAreasAsync(MySqlConnection connection, MySqlTransaction transaction,
        int dinosaurId, IReadOnlyList<string> areas, CancellationToken cancellationToken)
    {
        var sortOrder = 0;
        foreach (var area in areas)
        {
            await connection.ExecuteAsync(Command(
                "INSERT INTO extinct_animal_fossil_areas (extinct_animal_id, area, sort_order) " +
                "VALUES (@ExtinctAnimalId, @Area, @SortOrder)",
                cancellationToken, new { ExtinctAnimalId = dinosaurId, Area = area, SortOrder = sortOrder++ },
                transaction));
        }
    }

    private sealed class ExtinctAnimalFossilAreaRow
    {
        public int ExtinctAnimalId { get; set; }
        public string Area { get; set; } = string.Empty;
        public int SortOrder { get; set; }
    }
}
