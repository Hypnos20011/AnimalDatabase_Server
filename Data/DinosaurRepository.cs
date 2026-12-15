using System.Text.Json;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;
using Dapper;
using MySqlConnector;

namespace AnimalDatabase.Api.Data;

public class DinosaurRepository : IDinosaurRepository
{
    internal const string SelectDinosaurs =
        "SELECT d.id, d.created_at, d.updated_at, d.common_name, d.scientific_name, " +
        "d.name_meaning, d.clade, d.family, d.period, d.period_stage, " +
        "d.lived_mya_min, d.lived_mya_max, d.diet, d.locomotion, " +
        "d.length_mm_min, d.length_mm_max, d.height_mm_min, d.height_mm_max, " +
        "d.weight_grams_min, d.weight_grams_max, d.wingspan_mm_min, d.wingspan_mm_max, " +
        "d.fossil_region, d.discovered_year, d.named_by, " +
        "d.unknown_facts AS unknown_facts_json, d.profile, d.source_url, " +
        "d.status, d.submitted_by, d.reviewed_at, d.review_note, " +
        "ti.url AS thumbnail_url, ti.focus_x AS thumbnail_focus_x, ti.focus_y AS thumbnail_focus_y, " +
        "tm.content_hash AS thumbnail_content_hash, tm.variant_widths AS thumbnail_variant_widths, " +
        "tm.width AS thumbnail_width, tm.height AS thumbnail_height " +
        "FROM dinosaurs d " +
        "LEFT JOIN dinosaur_images ti ON ti.id = (SELECT i.id FROM dinosaur_images i " +
        "WHERE i.dinosaur_id = d.id ORDER BY i.sort_order, i.id LIMIT 1) " +
        "LEFT JOIN image_media tm ON tm.source_url = ti.url COLLATE utf8mb4_bin AND tm.status = 'ready'";

    internal const string ListSql =
        SelectDinosaurs + " WHERE d.status IN @Statuses" +
        " AND (@Period IS NULL OR d.period = @Period)" +
        " AND (@Diet IS NULL OR d.diet = @Diet)" +
        " ORDER BY d.common_name";

    private readonly string _connectionString;
    private readonly IMediaStorage _mediaStorage;

    public DinosaurRepository(IConfiguration configuration, IMediaStorage mediaStorage)
    {
        _connectionString = configuration.GetConnectionString("AnimalDatabase")
                            ?? throw new InvalidOperationException("Connection string 'AnimalDatabase' not found.");
        _mediaStorage = mediaStorage;
    }

    public async Task<IReadOnlyList<Dinosaur>> GetAllAsync(Role? viewer, string? period, string? diet)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<Dinosaur>(ListSql,
            new { Statuses = AnimalVisibility.StatusesFor(viewer), Period = period, Diet = diet });
        var dinosaurs = rows.ToList();
        await LoadFossilAreasAsync(connection, dinosaurs);
        SetThumbnails(dinosaurs);
        return dinosaurs;
    }

    public async Task<Dinosaur?> GetByIdAsync(int id, Role? viewer)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var dinosaur = await connection.QuerySingleOrDefaultAsync<Dinosaur>(
            $"{SelectDinosaurs} WHERE d.id = @Id AND d.status IN @Statuses",
            new { Id = id, Statuses = AnimalVisibility.StatusesFor(viewer) });
        if (dinosaur is null)
        {
            return null;
        }

        await LoadFossilAreasAsync(connection, [dinosaur]);
        await LoadFactSourcesAsync(connection, dinosaur);
        SetThumbnail(dinosaur);
        return dinosaur;
    }

    public async Task<bool> IsVisibleAsync(int id, Role? viewer)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var count = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM dinosaurs WHERE id = @Id AND status IN @Statuses",
            new { Id = id, Statuses = AnimalVisibility.StatusesFor(viewer) });
        return count > 0;
    }

    public async Task<IReadOnlyList<DinosaurImage>> GetImagesByDinosaurIdAsync(int dinosaurId, Role? viewer)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<DinosaurImage>(
            "SELECT i.*, m.content_hash AS media_content_hash, m.variant_widths AS media_variant_widths, " +
            "m.width AS media_width, m.height AS media_height FROM dinosaur_images i " +
            "JOIN dinosaurs d ON d.id = i.dinosaur_id " +
            "LEFT JOIN image_media m ON m.source_url = i.url COLLATE utf8mb4_bin AND m.status = 'ready' " +
            "WHERE i.dinosaur_id = @DinosaurId AND d.status IN @Statuses ORDER BY i.sort_order, i.id",
            new { DinosaurId = dinosaurId, Statuses = AnimalVisibility.StatusesFor(viewer) });
        var images = rows.ToList();
        foreach (var image in images)
        {
            image.Media = MediaPresentationFactory.Create(image.MediaContentHash, image.MediaVariantWidths,
                image.MediaWidth, image.MediaHeight, _mediaStorage);
        }

        return images;
    }

    public async Task<DinosaurCreateResult> CreateAsync(CreateDinosaurRequest request,
        IReadOnlyList<AnimalImage> images, Role submitter)
    {
        var status = submitter == Role.Admin ? AnimalStatus.Approved : AnimalStatus.Pending;
        var submittedBy = submitter == Role.Admin ? "admin" : "tester";
        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var duplicate = await FindScientificNameDuplicateAsync(connection, transaction, request.ScientificName);
        if (duplicate is not null)
        {
            await transaction.RollbackAsync();
            return new DinosaurCreateResult(DinosaurCreateStatus.DuplicateScientificName, null, duplicate);
        }

        var id = await connection.ExecuteScalarAsync<int>(
            """
            INSERT INTO dinosaurs (
                common_name, scientific_name, name_meaning, clade, family, period, period_stage,
                lived_mya_min, lived_mya_max, diet, locomotion,
                length_mm_min, length_mm_max, height_mm_min, height_mm_max,
                weight_grams_min, weight_grams_max, wingspan_mm_min, wingspan_mm_max,
                fossil_region, discovered_year, named_by, unknown_facts, profile, source_url,
                status, submitted_by, reviewed_at)
            VALUES (
                @CommonName, @ScientificName, @NameMeaning, @Clade, @Family, @Period, @PeriodStage,
                @LivedMyaMin, @LivedMyaMax, @Diet, @Locomotion,
                @LengthMmMin, @LengthMmMax, @HeightMmMin, @HeightMmMax,
                @WeightGramsMin, @WeightGramsMax, @WingspanMmMin, @WingspanMmMax,
                @FossilRegion, @DiscoveredYear, @NamedBy, @UnknownFactsJson, @Profile, @SourceUrl,
                @Status, @SubmittedBy, NULL);
            SELECT LAST_INSERT_ID();
            """,
            CreateParameters(request, status, submittedBy),
            transaction);

        await InsertImagesAsync(connection, transaction, id, images);
        await InsertFossilAreasAsync(connection, transaction, id, request.FossilAreas);
        if (request.FactSources is not null)
        {
            await ReplaceFactSourcesAsync(connection, transaction, id, request.FactSources);
        }

        await transaction.CommitAsync();
        return new DinosaurCreateResult(DinosaurCreateStatus.Created, await GetByIdAsync(id, Role.Admin));
    }

    public async Task<DinosaurWriteResult> UpdateAsync(int id, CreateDinosaurRequest request,
        IReadOnlyList<AnimalImage> images, Role editor)
    {
        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var existing = await connection.QuerySingleOrDefaultAsync<Dinosaur>(
            "SELECT id, scientific_name AS ScientificName, status FROM dinosaurs WHERE id = @Id FOR UPDATE",
            new { Id = id },
            transaction);
        if (existing is null)
        {
            await transaction.RollbackAsync();
            return new DinosaurWriteResult(DinosaurWriteStatus.NotFound, null);
        }

        if (editor == Role.Tester && existing.Status != AnimalStatus.Pending)
        {
            await transaction.RollbackAsync();
            return new DinosaurWriteResult(DinosaurWriteStatus.Forbidden, null);
        }

        var storedImages = await connection.QueryAsync<DinosaurImage>(
            "SELECT id, url, license_name, license_url, openverse_id FROM dinosaur_images " +
            "WHERE dinosaur_id = @Id FOR UPDATE",
            new { Id = id },
            transaction);
        var storedImagesById = storedImages.ToDictionary(image => image.Id);
        if (images.Any(image => image.Id != 0
                                && (!storedImagesById.TryGetValue(image.Id, out var storedImage)
                                    || !AnimalImageIdentity.Matches(image.Url, storedImage.Url))))
        {
            await transaction.RollbackAsync();
            return new DinosaurWriteResult(DinosaurWriteStatus.PhotosChanged, null);
        }

        if (!string.Equals(existing.ScientificName?.Trim(), request.ScientificName?.Trim(),
                StringComparison.OrdinalIgnoreCase))
        {
            var duplicate = await FindScientificNameDuplicateAsync(connection, transaction, request.ScientificName, id);
            if (duplicate is not null)
            {
                await transaction.RollbackAsync();
                return new DinosaurWriteResult(DinosaurWriteStatus.DuplicateScientificName, null, duplicate);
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
        await connection.ExecuteAsync(
            """
            UPDATE dinosaurs SET
                common_name = @CommonName,
                scientific_name = @ScientificName,
                name_meaning = @NameMeaning,
                clade = @Clade,
                family = @Family,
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
                named_by = @NamedBy,
                unknown_facts = @UnknownFactsJson,
                profile = @Profile,
                source_url = @SourceUrl
            WHERE id = @Id;
            """,
            parameters,
            transaction);

        await connection.ExecuteAsync("DELETE FROM dinosaur_images WHERE dinosaur_id = @Id", new { Id = id },
            transaction);
        await InsertImagesAsync(connection, transaction, id, images);
        await connection.ExecuteAsync("DELETE FROM dinosaur_fossil_areas WHERE dinosaur_id = @Id", new { Id = id },
            transaction);
        await InsertFossilAreasAsync(connection, transaction, id, request.FossilAreas);
        if (request.FactSources is not null)
        {
            await ReplaceFactSourcesAsync(connection, transaction, id, request.FactSources);
        }
        else
        {
            await RemoveObsoleteFactSourcesAsync(connection, transaction, id, request);
        }

        await transaction.CommitAsync();
        return new DinosaurWriteResult(DinosaurWriteStatus.Updated, await GetByIdAsync(id, Role.Admin));
    }

    public async Task<DinosaurDeleteResult> DeleteAsync(int id, bool pendingTesterOnly)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var affected = await connection.ExecuteAsync(
            pendingTesterOnly
                ? "DELETE FROM dinosaurs WHERE id = @Id AND status = 'pending' AND submitted_by = 'tester'"
                : "DELETE FROM dinosaurs WHERE id = @Id",
            new { Id = id });
        if (affected > 0)
        {
            return new DinosaurDeleteResult(DinosaurDeleteStatus.Deleted);
        }

        if (!pendingTesterOnly)
        {
            return new DinosaurDeleteResult(DinosaurDeleteStatus.NotFound);
        }

        var exists = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM dinosaurs WHERE id = @Id",
            new { Id = id });
        return new DinosaurDeleteResult(exists == 0 ? DinosaurDeleteStatus.NotFound : DinosaurDeleteStatus.Forbidden);
    }

    public async Task<IReadOnlyList<DinosaurNameRow>> ListNamesAsync()
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<DinosaurNameRow>(
            "SELECT id AS Id, common_name AS CommonName, scientific_name AS ScientificName, status AS Status " +
            "FROM dinosaurs");
        return rows.AsList();
    }

    public async Task<IReadOnlyList<Dinosaur>> GetPendingAsync()
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<Dinosaur>(
            $"{SelectDinosaurs} WHERE d.status = @Status ORDER BY d.created_at, d.id",
            new { Status = AnimalStatus.Pending });
        var dinosaurs = rows.ToList();
        await LoadFossilAreasAsync(connection, dinosaurs);
        SetThumbnails(dinosaurs);
        return dinosaurs;
    }

    public async Task<DinosaurReviewResult> ApproveAsync(int id)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var affected = await connection.ExecuteAsync(
            "UPDATE dinosaurs SET status = 'approved', reviewed_at = CURRENT_TIMESTAMP, review_note = NULL WHERE id = @Id AND status = 'pending'",
            new { Id = id });
        return await GetReviewResultAsync(connection, id, affected);
    }

    public async Task<DinosaurReviewResult> RejectAsync(int id, string? note)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var trimmedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var affected = await connection.ExecuteAsync(
            "UPDATE dinosaurs SET status = 'rejected', reviewed_at = CURRENT_TIMESTAMP, review_note = @Note WHERE id = @Id AND status = 'pending'",
            new { Id = id, Note = trimmedNote });
        return await GetReviewResultAsync(connection, id, affected);
    }

    private static async Task<ScientificNameDuplicate?> FindScientificNameDuplicateAsync(MySqlConnection connection,
        MySqlTransaction transaction, string? scientificName, int? excludedId = null)
    {
        if (string.IsNullOrWhiteSpace(scientificName))
        {
            return null;
        }

        var matches = await connection.QueryAsync<ScientificNameDuplicate>(
            "SELECT id AS Id, common_name AS CommonName, scientific_name AS ScientificName, status AS Status " +
            "FROM dinosaurs WHERE scientific_name IS NOT NULL AND TRIM(scientific_name) <> ''",
            transaction: transaction);
        return ScientificNameDuplicateMatcher.Find(scientificName, matches, excludedId);
    }

    private void SetThumbnails(IEnumerable<Dinosaur> dinosaurs)
    {
        foreach (var dinosaur in dinosaurs)
        {
            SetThumbnail(dinosaur);
        }
    }

    private void SetThumbnail(Dinosaur dinosaur)
    {
        dinosaur.Thumbnail = MediaPresentationFactory.Create(
            dinosaur.ThumbnailContentHash, dinosaur.ThumbnailVariantWidths, dinosaur.ThumbnailWidth,
            dinosaur.ThumbnailHeight, _mediaStorage);
    }

    private static async Task<DinosaurReviewResult> GetReviewResultAsync(MySqlConnection connection, int id,
        int affected)
    {
        if (affected > 0)
        {
            return new DinosaurReviewResult(DinosaurReviewStatus.Done);
        }

        var status = await connection.QuerySingleOrDefaultAsync<string>(
            "SELECT status FROM dinosaurs WHERE id = @Id",
            new { Id = id });
        return new DinosaurReviewResult(status is null
            ? DinosaurReviewStatus.NotFound
            : DinosaurReviewStatus.NotPending);
    }

    private static DynamicParameters ToParameters(CreateDinosaurRequest request)
    {
        var parameters = new DynamicParameters();
        parameters.Add("CommonName", request.CommonName.Trim());
        parameters.Add("ScientificName", string.IsNullOrWhiteSpace(request.ScientificName)
            ? null
            : request.ScientificName.Trim());
        parameters.Add("NameMeaning", BlankToNull(request.NameMeaning));
        parameters.Add("Clade", BlankToNull(request.Clade));
        parameters.Add("Family", BlankToNull(request.Family));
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
        parameters.Add("NamedBy", BlankToNull(request.NamedBy));
        parameters.Add("UnknownFactsJson", request.UnknownFacts is { Count: > 0 }
            ? JsonSerializer.Serialize(request.UnknownFacts)
            : null);
        parameters.Add("Profile", request.Profile);
        parameters.Add("SourceUrl", BlankToNull(request.SourceUrl));
        return parameters;
    }

    private static DynamicParameters CreateParameters(CreateDinosaurRequest request, string status, string submittedBy)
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
        int dinosaurId, IEnumerable<AnimalImage> images)
    {
        var sortOrder = 0;
        foreach (var image in images)
        {
            await connection.ExecuteAsync(
                """
                INSERT INTO dinosaur_images (
                    dinosaur_id, kind, url, caption, attribution, source_page_url, license_name, license_url,
                    openverse_id, focus_x, focus_y, sort_order)
                VALUES (
                    @DinosaurId, @Kind, @Url, @Caption, @Attribution, @SourcePageUrl, @LicenseName, @LicenseUrl,
                    @OpenverseId, @FocusX, @FocusY, @SortOrder);
                """,
                new
                {
                    DinosaurId = dinosaurId,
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
                },
                transaction);
        }
    }

    private static async Task LoadFactSourcesAsync(MySqlConnection connection, Dinosaur dinosaur)
    {
        var rows = await connection.QueryAsync<AnimalFactSource>(
            "SELECT fact AS Fact, source_kind AS SourceKind, dataset_key AS DatasetKey, " +
            "label AS Label, source_url AS SourceUrl, detail AS Detail " +
            "FROM dinosaur_fact_sources WHERE dinosaur_id = @DinosaurId ORDER BY fact",
            new { DinosaurId = dinosaur.Id });
        dinosaur.FactSources = rows.AsList();
    }

    private static async Task ReplaceFactSourcesAsync(MySqlConnection connection, MySqlTransaction transaction,
        int dinosaurId, IEnumerable<AnimalFactSource> factSources)
    {
        await connection.ExecuteAsync("DELETE FROM dinosaur_fact_sources WHERE dinosaur_id = @DinosaurId",
            new { DinosaurId = dinosaurId }, transaction);
        foreach (var source in factSources)
        {
            await connection.ExecuteAsync(
                "INSERT INTO dinosaur_fact_sources (dinosaur_id, fact, source_kind, dataset_key, label, source_url, detail) " +
                "VALUES (@DinosaurId, @Fact, @SourceKind, @DatasetKey, @Label, @SourceUrl, @Detail)",
                new
                {
                    DinosaurId = dinosaurId,
                    source.Fact,
                    source.SourceKind,
                    source.DatasetKey,
                    source.Label,
                    source.SourceUrl,
                    source.Detail
                }, transaction);
        }
    }

    private static async Task RemoveObsoleteFactSourcesAsync(MySqlConnection connection, MySqlTransaction transaction,
        int dinosaurId, CreateDinosaurRequest request)
    {
        var storedFacts = await connection.QueryAsync<string>(
            "SELECT fact FROM dinosaur_fact_sources WHERE dinosaur_id = @DinosaurId FOR UPDATE",
            new { DinosaurId = dinosaurId }, transaction);
        foreach (var fact in storedFacts)
        {
            if (!DinosaurFactSourceValidator.HasValue(request, fact))
            {
                await connection.ExecuteAsync(
                    "DELETE FROM dinosaur_fact_sources WHERE dinosaur_id = @DinosaurId AND fact = @Fact",
                    new { DinosaurId = dinosaurId, Fact = fact }, transaction);
            }
        }
    }

    private static async Task LoadFossilAreasAsync(MySqlConnection connection, IReadOnlyList<Dinosaur> dinosaurs)
    {
        if (dinosaurs.Count == 0)
        {
            return;
        }

        var rows = await connection.QueryAsync<DinosaurFossilAreaRow>(
            "SELECT dinosaur_id AS DinosaurId, area AS Area, sort_order AS SortOrder " +
            "FROM dinosaur_fossil_areas WHERE dinosaur_id IN @Ids ORDER BY dinosaur_id, sort_order, area",
            new { Ids = dinosaurs.Select(dinosaur => dinosaur.Id).ToArray() });
        var areasByDinosaur = dinosaurs.Select(dinosaur => dinosaur.Id).Distinct()
            .ToDictionary(id => id, _ => new List<string>());
        foreach (var row in rows.OrderBy(row => row.DinosaurId).ThenBy(row => row.SortOrder)
                     .ThenBy(row => row.Area, StringComparer.Ordinal))
        {
            if (areasByDinosaur.TryGetValue(row.DinosaurId, out var areas))
            {
                areas.Add(row.Area);
            }
        }

        foreach (var dinosaur in dinosaurs)
        {
            dinosaur.FossilAreas = areasByDinosaur[dinosaur.Id];
        }
    }

    private static async Task InsertFossilAreasAsync(MySqlConnection connection, MySqlTransaction transaction,
        int dinosaurId, IReadOnlyList<string> areas)
    {
        var sortOrder = 0;
        foreach (var area in areas)
        {
            await connection.ExecuteAsync(
                "INSERT INTO dinosaur_fossil_areas (dinosaur_id, area, sort_order) " +
                "VALUES (@DinosaurId, @Area, @SortOrder)",
                new { DinosaurId = dinosaurId, Area = area, SortOrder = sortOrder++ },
                transaction);
        }
    }

    private sealed class DinosaurFossilAreaRow
    {
        public int DinosaurId { get; set; }
        public string Area { get; set; } = string.Empty;
        public int SortOrder { get; set; }
    }
}
