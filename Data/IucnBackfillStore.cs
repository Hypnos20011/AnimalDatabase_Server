using AnimalDatabase.Api.Models;
using Dapper;
using MySqlConnector;

namespace AnimalDatabase.Api.Data;

public sealed class IucnBackfillStore : IIucnBackfillStore
{
    private readonly string _connectionString;

    public IucnBackfillStore(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("AnimalDatabase") ?? string.Empty;
    }

    public async Task<IucnBackfillAnimal?> GetAnimalAsync(int id, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        return await connection.QuerySingleOrDefaultAsync<IucnBackfillAnimal>(new CommandDefinition(
            "SELECT id, scientific_name, is_domesticated, iucn_status, iucn_taxon_id, iucn_status_source, " +
            "iucn_assessment_id, iucn_assessment_year, iucn_red_list_version FROM animals WHERE id = @Id",
            new { Id = id }, cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<IucnBackfillAnimal>> GetAnimalsForBackfillAsync(
        CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<IucnBackfillAnimal>(new CommandDefinition(
            "SELECT id, scientific_name, is_domesticated, iucn_status, iucn_taxon_id, iucn_status_source, " +
            "iucn_assessment_id, iucn_assessment_year, iucn_red_list_version FROM animals ORDER BY id",
            cancellationToken: cancellationToken));
        return rows.AsList();
    }


    public async Task<bool> UpdateIucnStatusAsync(int id, int? taxonId, string status, int assessmentId,
        int? assessmentYear, string version, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var affected = await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE animals SET iucn_status = @Status, " +
            "iucn_taxon_id = COALESCE(iucn_taxon_id, @TaxonId), iucn_status_source = 'iucn-red-list', " +
            "iucn_assessment_id = @AssessmentId, iucn_assessment_year = @AssessmentYear, " +
            "iucn_red_list_version = @Version WHERE id = @Id " +
            "AND (@TaxonId IS NULL OR iucn_taxon_id IS NULL OR iucn_taxon_id = @TaxonId) " +
            "AND NOT (iucn_status <=> @Status AND " +
            "iucn_taxon_id <=> COALESCE(iucn_taxon_id, @TaxonId) AND " +
            "iucn_status_source <=> 'iucn-red-list' AND iucn_assessment_id <=> @AssessmentId AND " +
            "iucn_assessment_year <=> @AssessmentYear AND iucn_red_list_version <=> @Version)",
            new
            {
                Id = id,
                TaxonId = taxonId,
                Status = status,
                AssessmentId = assessmentId,
                AssessmentYear = assessmentYear,
                Version = version
            }, cancellationToken: cancellationToken));
        return affected > 0;
    }

    public async Task<string?> GetLatestRedListVersionAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        return await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT iucn_red_list_version FROM animals " +
            "WHERE iucn_red_list_version IS NOT NULL AND iucn_red_list_version <> '' " +
            "ORDER BY CAST(SUBSTRING_INDEX(iucn_red_list_version, '-', 1) AS UNSIGNED) DESC, " +
            "CAST(SUBSTRING_INDEX(iucn_red_list_version, '-', -1) AS UNSIGNED) DESC LIMIT 1",
            cancellationToken: cancellationToken));
    }
}