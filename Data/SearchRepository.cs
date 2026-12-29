using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services.Media;
using Dapper;
using MySqlConnector;

namespace AnimalDatabase.Api.Data;

public class SearchRepository : ISearchRepository
{
    internal const string InsertSearchSql = """
        INSERT INTO searches (animal_id)
        SELECT a.id FROM animals a WHERE a.id = @AnimalId AND a.status = 'approved';
        """;
    private readonly string _connectionString;
    private readonly IMediaStorage _mediaStorage;

    public SearchRepository(IConfiguration configuration, IMediaStorage mediaStorage)
    {
        _connectionString = configuration.GetConnectionString("AnimalDatabase")
                            ?? throw new InvalidOperationException("Connection string 'AnimalDatabase' not found.");
        _mediaStorage = mediaStorage;
    }

    public async Task<bool> AddAsync(CreateSearchRequest request, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var affected = await connection.ExecuteAsync(new CommandDefinition(InsertSearchSql,
            new { request.AnimalId }, cancellationToken: cancellationToken));
        return affected > 0;
    }

    public async Task<IReadOnlyList<TopSearch>> GetTopAsync(int limit, int? days, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<TopSearch>(new CommandDefinition(
            """
            SELECT
                a.id AS animal_id,
                a.common_name,
                ti.url AS thumbnail_url,
                tm.content_hash AS thumbnail_content_hash,
                tm.variant_widths AS thumbnail_variant_widths,
                tm.width AS thumbnail_width,
                tm.height AS thumbnail_height,
                COUNT(*) AS search_count
            FROM searches s
            JOIN animals a ON a.id = s.animal_id AND a.status = 'approved'
            LEFT JOIN animal_images ti ON ti.id = (SELECT i.id FROM animal_images i
                WHERE i.animal_id = a.id ORDER BY i.sort_order, i.id LIMIT 1)
            LEFT JOIN image_media tm ON tm.source_url = ti.url COLLATE utf8mb4_bin AND tm.status = 'ready'
            WHERE @Days IS NULL OR s.searched_at >= NOW() - INTERVAL @Days DAY
            GROUP BY a.id, a.common_name, ti.url, tm.content_hash, tm.variant_widths, tm.width, tm.height
            ORDER BY search_count DESC, a.common_name
            LIMIT @Limit;
            """,
            new { Limit = limit, Days = days }, cancellationToken: cancellationToken));
        var topSearches = rows.ToList();
        foreach (var result in topSearches)
        {
            result.Thumbnail = MediaPresentationFactory.Create(result.ThumbnailContentHash,
                result.ThumbnailVariantWidths, result.ThumbnailWidth, result.ThumbnailHeight, _mediaStorage);
        }

        return topSearches;
    }
}