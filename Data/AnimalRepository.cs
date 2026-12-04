using AnimalDatabase.Api.Localization;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using Dapper;
using MySqlConnector;

namespace AnimalDatabase.Api.Data;

public class AnimalRepository : IAnimalTranslationStore, IAnimalRepository
{
    private const string SelectAnimals =
        "SELECT a.id," +
        " a.created_at," +
        " a.updated_at," +
        "COALESCE(t.common_name, a.common_name) AS common_name, " +
        "a.scientific_name," +
        " a.family," +
        " a.taxonomic_class," +
        " a.is_domesticated," +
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
        " COALESCE(t.habitat, a.habitat) AS habitat, " +
        "COALESCE(t.range_region, a.range_region) AS range_region, " +
        "COALESCE(t.profile, a.profile) AS profile, " +
        "a.source_url, " +
        "a.status, a.submitted_by, a.reviewed_at, a.review_note, " +
        "(SELECT i.url FROM animal_images i WHERE i.animal_id = a.id ORDER BY i.sort_order, i.id LIMIT 1) " +
        "AS thumbnail_url FROM animals a" +
        " LEFT JOIN animal_translations t ON t.animal_id = a.id AND t.language = @Language";

    private readonly string _connectionString;

    public AnimalRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("AnimalDatabase")
                            ?? throw new InvalidOperationException("Connection string 'AnimalDatabase' not found.");
    }

    public async Task<IReadOnlyList<Animal>> GetAllAsync(string language, Role? viewer)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<Animal>($"{SelectAnimals} WHERE a.status IN @Statuses ORDER BY common_name",
            new { Language = language, Statuses = AnimalVisibility.StatusesFor(viewer) });
        var animals = rows.ToList();
        await LoadHabitatTypesAsync(connection, animals);
        return animals;
    }

    public async Task<Animal?> GetByIdAsync(int id, string language, Role? viewer)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var animal = await connection.QuerySingleOrDefaultAsync<Animal>(
            $"{SelectAnimals} WHERE a.id = @Id AND a.status IN @Statuses",
            new { Id = id, Language = language, Statuses = AnimalVisibility.StatusesFor(viewer) });
        if (animal is null)
        {
            return null;
        }

        await LoadHabitatTypesAsync(connection, [animal]);
        return animal;
    }

    public async Task<bool> IsVisibleAsync(int id, Role? viewer)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var count = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM animals WHERE id = @Id AND status IN @Statuses",
            new { Id = id, Statuses = AnimalVisibility.StatusesFor(viewer) });
        return count > 0;
    }

    public async Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<AnimalImage>(
            "SELECT i.* FROM animal_images i JOIN animals a ON a.id = i.animal_id WHERE i.animal_id = @AnimalId AND a.status IN @Statuses ORDER BY i.sort_order, i.id",
            new { AnimalId = animalId, Statuses = AnimalVisibility.StatusesFor(viewer) });
        return rows.ToList();
    }

    public async Task<Animal> CreateAsync(CreateAnimalRequest request, Role submitter)
    {
        var status = submitter == Role.Admin ? AnimalStatus.Approved : AnimalStatus.Pending;
        var submittedBy = submitter == Role.Admin ? "admin" : "tester";
        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var id = await connection.ExecuteScalarAsync<int>(
            """
            INSERT INTO animals (
                common_name, scientific_name, family, taxonomic_class, is_domesticated,
                length_mm_min, length_mm_max, wingspan_mm_min, wingspan_mm_max, leg_span_mm_min, leg_span_mm_max,
                height_mm_min, height_mm_max,
                weight_grams_min, weight_grams_max, lifespan_months_min, lifespan_months_max,
                iucn_status, iucn_taxon_id, habitat, range_region, profile, source_url,
                status, submitted_by, reviewed_at)
            VALUES (
                @CommonName, @ScientificName, @Family, @TaxonomicClass, @IsDomesticated,
                @LengthMmMin, @LengthMmMax, @WingspanMmMin, @WingspanMmMax, @LegSpanMmMin, @LegSpanMmMax,
                @HeightMmMin, @HeightMmMax,
                @WeightGramsMin, @WeightGramsMax, @LifespanMonthsMin, @LifespanMonthsMax,
                @IucnStatus, @IucnTaxonId, @Habitat, @RangeRegion, @Profile, @SourceUrl,
                @Status, @SubmittedBy, NULL);
            SELECT LAST_INSERT_ID();
            """,
            CreateParameters(request, status, submittedBy),
            transaction);

        await InsertImagesAsync(connection, transaction, id, request.Images);
        await InsertHabitatTypesAsync(connection, transaction, id, request.HabitatTypes);

        await transaction.CommitAsync();
        return (await GetByIdAsync(id, SupportedLanguages.Default, Role.Admin))!;
    }

    public async Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request, Role editor)
    {
        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var status = await connection.QuerySingleOrDefaultAsync<string>(
            "SELECT status FROM animals WHERE id = @Id FOR UPDATE",
            new { Id = id },
            transaction);
        if (status is null)
        {
            await transaction.RollbackAsync();
            return new AnimalWriteResult(AnimalWriteStatus.NotFound, null);
        }

        if (editor == Role.Tester && status != AnimalStatus.Pending)
        {
            await transaction.RollbackAsync();
            return new AnimalWriteResult(AnimalWriteStatus.Forbidden, null);
        }

        var parameters = ToParameters(request);
        parameters.Add("Id", id);
        await connection.ExecuteAsync(
            """
            UPDATE animals SET
                common_name = @CommonName,
                scientific_name = @ScientificName,
                family = @Family,
                taxonomic_class = @TaxonomicClass,
                is_domesticated = @IsDomesticated,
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
                habitat = @Habitat,
                range_region = @RangeRegion,
                profile = @Profile,
                source_url = @SourceUrl
            WHERE id = @Id;
            """,
            parameters,
            transaction);

        await connection.ExecuteAsync(
            "DELETE FROM animal_images WHERE animal_id = @Id",
            new { Id = id },
            transaction);
        await InsertImagesAsync(connection, transaction, id, request.Images);
        await connection.ExecuteAsync(
            "DELETE FROM animal_habitat_types WHERE animal_id = @Id",
            new { Id = id },
            transaction);
        await InsertHabitatTypesAsync(connection, transaction, id, request.HabitatTypes);

        await transaction.CommitAsync();
        return new AnimalWriteResult(
            AnimalWriteStatus.Updated,
            await GetByIdAsync(id, SupportedLanguages.Default, Role.Admin));
    }

    public async Task<IReadOnlyList<Animal>> GetPendingAsync(string language)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<Animal>(
            $"{SelectAnimals} WHERE a.status = @Status ORDER BY a.created_at, a.id",
            new { Language = language, Status = AnimalStatus.Pending });
        var animals = rows.ToList();
        await LoadHabitatTypesAsync(connection, animals);
        return animals;
    }

    public async Task<bool> SaveTranslationAsync(int id, string language, AnimalTexts texts)
    {
        await using var connection = new MySqlConnection(_connectionString);

        var exists = await connection.ExecuteScalarAsync<int>
        (
            "SELECT COUNT(*) FROM animals WHERE id = @Id",
            new { Id = id }
        );
        if (exists == 0)
        {
            return false;
        }

        await connection.ExecuteAsync(
            """"
            INSERT INTO animal_translations(animal_id, language, common_name, habitat, range_region, profile)
            VALUES (@Id, @Language, @CommonName, @Habitat, @RangeRegion, @Profile)
            ON DUPLICATE KEY UPDATE common_name = VALUES(common_name), habitat = VALUES(habitat),  range_region = VALUES(range_region), profile = VALUES(profile)
            """",
            new { Id = id, Language = language, texts.CommonName, texts.Habitat, texts.RangeRegion, texts.Profile });

        return true;
    }

    public async Task<AnimalTexts?> GetTranslationAsync(int id, string language)
    {
        await using var connection = new MySqlConnection(_connectionString);
        return await connection.QuerySingleOrDefaultAsync<AnimalTexts>(
            """
            SELECT common_name, habitat, range_region, profile
            FROM animal_translations 
            WHERE animal_id = @Id AND language = @Language
            """,
            new { Id = id, Language = language });
    }

    public async Task<EnglishAnimal?> GetEnglishAsync(int id)
    {
        await using var connection = new MySqlConnection(_connectionString);
        return await connection.QuerySingleOrDefaultAsync<EnglishAnimal>(
            """
            SELECT id, common_name, habitat, range_region, profile
            FROM animals
            WHERE id = @Id AND status = 'approved'
            """,
            new { Id = id });
    }

    public async Task<IReadOnlyList<EnglishAnimalRecord>> ListEnglishAsync()
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<TranslationListRow>(
            """
            SELECT a.id,
                   a.common_name,
                   a.habitat,
                   a.range_region,
                   a.profile,
                   german.animal_id AS de_animal_id,
                   german.common_name AS de_common_name,
                   german.habitat AS de_habitat,
                   german.range_region AS de_range_region,
                   german.profile AS de_profile,
                   french.animal_id AS fr_animal_id,
                   french.common_name AS fr_common_name,
                   french.habitat AS fr_habitat,
                   french.range_region AS fr_range_region,
                   french.profile AS fr_profile
            FROM animals a
            LEFT JOIN animal_translations german ON german.animal_id = a.id AND german.language = 'de'
            LEFT JOIN animal_translations french ON french.animal_id = a.id AND french.language = 'fr'
            WHERE a.status = 'approved'
            ORDER BY a.id
            """);
        return rows.Select(ToRecord).ToList();
    }

    public async Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var affected = await connection.ExecuteAsync(
            pendingTesterOnly
                ? "DELETE FROM animals WHERE id = @Id AND status = 'pending' AND submitted_by = 'tester'"
                : "DELETE FROM animals WHERE id = @Id",
            new { Id = id });
        if (affected > 0)
        {
            return new AnimalDeleteResult(AnimalDeleteStatus.Deleted);
        }

        if (!pendingTesterOnly)
        {
            return new AnimalDeleteResult(AnimalDeleteStatus.NotFound);
        }

        var exists = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM animals WHERE id = @Id",
            new { Id = id });
        return new AnimalDeleteResult(exists == 0 ? AnimalDeleteStatus.NotFound : AnimalDeleteStatus.Forbidden);
    }

    public async Task<AnimalReviewResult> ApproveAsync(int id)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var affected = await connection.ExecuteAsync(
            "UPDATE animals SET status = 'approved', reviewed_at = CURRENT_TIMESTAMP, review_note = NULL WHERE id = @Id AND status = 'pending'",
            new { Id = id });
        return await GetReviewResultAsync(connection, id, affected);
    }

    public async Task<AnimalReviewResult> RejectAsync(int id, string? note)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var trimmedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var affected = await connection.ExecuteAsync(
            "UPDATE animals SET status = 'rejected', reviewed_at = CURRENT_TIMESTAMP, review_note = @Note WHERE id = @Id AND status = 'pending'",
            new { Id = id, Note = trimmedNote });
        return await GetReviewResultAsync(connection, id, affected);
    }

    private static async Task<AnimalReviewResult> GetReviewResultAsync(MySqlConnection connection, int id, int affected)
    {
        if (affected > 0)
        {
            return new AnimalReviewResult(AnimalReviewStatus.Done);
        }

        var status = await connection.QuerySingleOrDefaultAsync<string>(
            "SELECT status FROM animals WHERE id = @Id",
            new { Id = id });
        return new AnimalReviewResult(status is null ? AnimalReviewStatus.NotFound : AnimalReviewStatus.NotPending);
    }

    private static EnglishAnimalRecord ToRecord(TranslationListRow row)
    {
        return new EnglishAnimalRecord
        {
            English = new EnglishAnimal
            {
                Id = row.Id,
                CommonName = row.CommonName,
                Habitat = row.Habitat,
                RangeRegion = row.RangeRegion,
                Profile = row.Profile
            },
            German = row.DeAnimalId is null
                ? null
                : new AnimalTexts
                {
                    CommonName = row.DeCommonName,
                    Habitat = row.DeHabitat,
                    RangeRegion = row.DeRangeRegion,
                    Profile = row.DeProfile
                },
            French = row.FrAnimalId is null
                ? null
                : new AnimalTexts
                {
                    CommonName = row.FrCommonName,
                    Habitat = row.FrHabitat,
                    RangeRegion = row.FrRangeRegion,
                    Profile = row.FrProfile
                }
        };
    }

    internal static DynamicParameters ToParameters(CreateAnimalRequest request)
    {
        var parameters = new DynamicParameters();
        parameters.Add("CommonName", request.CommonName);
        parameters.Add("ScientificName", request.ScientificName);
        parameters.Add("Family", request.Family);
        parameters.Add("TaxonomicClass", request.TaxonomicClass);
        parameters.Add("IsDomesticated", request.IsDomesticated);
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
        parameters.Add("Habitat", request.Habitat);
        parameters.Add("RangeRegion", request.RangeRegion);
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
        IEnumerable<CreateAnimalImageRequest> images)
    {
        var sortOrder = 0;
        foreach (var image in images)
        {
            await connection.ExecuteAsync(
                """
                INSERT INTO animal_images (animal_id, kind, url, caption, attribution, source_page_url, sort_order)
                VALUES (@AnimalId, @Kind, @Url, @Caption, @Attribution, @SourcePageUrl, @SortOrder);
                """,
                new
                {
                    AnimalId = animalId, image.Kind, Url = WikimediaUrl.Normalize(image.Url), image.Caption, image.Attribution, image.SourcePageUrl,
                    SortOrder = sortOrder++
                },
                transaction);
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
        IReadOnlyList<string> habitatTypes) =>
        habitatTypes.Select((habitatType, sortOrder) => new AnimalHabitatTypeRow
        {
            AnimalId = animalId,
            HabitatType = habitatType,
            SortOrder = sortOrder
        })
            .ToList();

    private static async Task LoadHabitatTypesAsync(MySqlConnection connection, IReadOnlyList<Animal> animals)
    {
        if (animals.Count == 0)
        {
            return;
        }

        var rows = await connection.QueryAsync<AnimalHabitatTypeRow>(
            "SELECT animal_id AS AnimalId, habitat_type AS HabitatType, sort_order AS SortOrder " +
            "FROM animal_habitat_types WHERE animal_id IN @Ids ORDER BY animal_id, sort_order, habitat_type",
            new { Ids = animals.Select(animal => animal.Id).ToArray() });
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
        IReadOnlyList<string> habitatTypes)
    {
        foreach (var row in BuildHabitatTypeRows(animalId, habitatTypes))
        {
            await connection.ExecuteAsync(
                "INSERT INTO animal_habitat_types (animal_id, habitat_type, sort_order) " +
                "VALUES (@AnimalId, @HabitatType, @SortOrder)",
                row,
                transaction);
        }
    }

    private sealed class TranslationListRow
    {
        public int Id { get; set; }
        public string? CommonName { get; set; }
        public string? Habitat { get; set; }
        public string? RangeRegion { get; set; }
        public string? Profile { get; set; }
        public int? DeAnimalId { get; set; }
        public string? DeCommonName { get; set; }
        public string? DeHabitat { get; set; }
        public string? DeRangeRegion { get; set; }
        public string? DeProfile { get; set; }
        public int? FrAnimalId { get; set; }
        public string? FrCommonName { get; set; }
        public string? FrHabitat { get; set; }
        public string? FrRangeRegion { get; set; }
        public string? FrProfile { get; set; }
    }
}

internal sealed class AnimalHabitatTypeRow
{
    public int AnimalId { get; set; }
    public string HabitatType { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}