using AnimalDatabase.Api.Models;
using Dapper;
using MySqlConnector;

namespace AnimalDatabase.Api.Data;

public class StatsRepository : IStatsRepository
{
    internal const string AnimalsMissingRangeAreasSql =
        "SELECT COUNT(*) FROM animals a WHERE a.status = 'approved' " +
        "AND NOT EXISTS (SELECT 1 FROM animal_range_areas r WHERE r.animal_id = a.id)";

    internal const string IucnStatusCountsSql =
        "SELECT COALESCE(iucn_status, 'not set'), COUNT(*) FROM animals WHERE status = 'approved' GROUP BY 1";

    private readonly string _connectionString;

    public StatsRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("AnimalDatabase")
                            ?? throw new InvalidOperationException("Connection string 'AnimalDatabase' not found.");
    }

    public async Task<AnimalStats> GetStatsAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var stats = new AnimalStats();
        stats.TotalAnimals = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM animals WHERE status = 'approved'", cancellationToken: cancellationToken));
        stats.AnimalsMissingRangeAreas = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            AnimalsMissingRangeAreasSql, cancellationToken: cancellationToken));

        var classRows = await connection.QueryAsync<(string Name, long Count)>(new CommandDefinition(
            "SELECT COALESCE(taxonomic_class, 'unknown'), COUNT(*) FROM animals WHERE status = 'approved' GROUP BY 1",
            cancellationToken: cancellationToken));
        stats.ByClass = classRows.ToDictionary(row => row.Name, row => (int)row.Count);
        var iucnRows = await connection.QueryAsync<(string Name, long Count)>(new CommandDefinition(
            IucnStatusCountsSql, cancellationToken: cancellationToken));
        stats.ByIucnStatus = iucnRows.ToDictionary(row => row.Name, row => (int)row.Count);
        var habitatRows = await connection.QueryAsync<(string Name, long Count)>(new CommandDefinition(
            "SELECT h.habitat_type, COUNT(*) FROM animal_habitat_types h " +
            "JOIN animals a ON a.id = h.animal_id WHERE a.status = 'approved' GROUP BY h.habitat_type",
            cancellationToken: cancellationToken));
        stats.ByHabitatType = habitatRows.ToDictionary(row => row.Name, row => (int)row.Count);
        var animalsWithoutHabitatTypes = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM animals a WHERE a.status = 'approved' " +
            "AND NOT EXISTS (SELECT 1 FROM animal_habitat_types h WHERE h.animal_id = a.id)",
            cancellationToken: cancellationToken));
        if (animalsWithoutHabitatTypes > 0)
        {
            stats.ByHabitatType["unknown"] = animalsWithoutHabitatTypes;
        }

        return stats;
    }
}