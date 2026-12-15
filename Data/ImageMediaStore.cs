using AnimalDatabase.Api.Services.Media;
using Dapper;
using MySqlConnector;

namespace AnimalDatabase.Api.Data;

public sealed class ImageMediaStore : IImageMediaStore
{
    internal const string SyncSql =
        "INSERT IGNORE INTO image_media (source_url) " +
        "SELECT DISTINCT source_url FROM (" +
        "SELECT url COLLATE utf8mb4_bin AS source_url FROM animal_images " +
        "UNION SELECT url COLLATE utf8mb4_bin AS source_url FROM extinct_animal_images" +
        ") sources";

    internal const string OrphanSql =
        """
        SELECT m.*,
            EXISTS(
                SELECT 1 FROM image_media other_media
                WHERE other_media.content_hash = m.content_hash AND other_media.id <> m.id
                AND (
                    EXISTS (
                        SELECT 1 FROM animal_images live_image
                        WHERE other_media.source_url = live_image.url COLLATE utf8mb4_bin
                    )
                    OR EXISTS (
                        SELECT 1 FROM extinct_animal_images live_image
                        WHERE other_media.source_url = live_image.url COLLATE utf8mb4_bin
                    )
                )
            ) AS content_hash_in_use
        FROM image_media m
        WHERE m.updated_at < UTC_TIMESTAMP() - INTERVAL 10 MINUTE
            AND NOT EXISTS (SELECT 1 FROM animal_images i WHERE m.source_url = i.url COLLATE utf8mb4_bin)
            AND NOT EXISTS (SELECT 1 FROM extinct_animal_images i WHERE m.source_url = i.url COLLATE utf8mb4_bin)
        ORDER BY m.id
        """;

    private readonly string _connectionString;

    public ImageMediaStore(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("AnimalDatabase") ?? string.Empty;
    }

    public async Task SyncAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        await connection.ExecuteAsync(new CommandDefinition(
            SyncSql,
            cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<ImageMediaRecord>> GetOrphansAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var records = await connection.QueryAsync<ImageMediaRecord>(new CommandDefinition(
            OrphanSql,
            cancellationToken: cancellationToken));
        return records.AsList();
    }

    public async Task DeleteOrphansAsync(IReadOnlyCollection<int> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return;
        }

        await using var connection = new MySqlConnection(_connectionString);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM image_media WHERE id IN @Ids",
            new { Ids = ids },
            cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<ImageMediaRecord>> GetReadyAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var records = await connection.QueryAsync<ImageMediaRecord>(new CommandDefinition(
            "SELECT * FROM image_media WHERE status = 'ready' ORDER BY id",
            cancellationToken: cancellationToken));
        return records.AsList();
    }

    public async Task MarkPendingAsync(int id, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE image_media SET status = 'pending', content_hash = NULL, width = NULL, height = NULL,
                variant_widths = NULL, bytes_total = NULL, attempts = 0, next_attempt_at = NULL, last_error = NULL
            WHERE id = @Id
            """,
            new { Id = id },
            cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<ImageMediaRecord>> GetDueAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var records = await connection.QueryAsync<ImageMediaRecord>(new CommandDefinition(
            "SELECT * FROM image_media WHERE status = 'pending' AND (next_attempt_at IS NULL OR next_attempt_at <= UTC_TIMESTAMP()) ORDER BY id",
            cancellationToken: cancellationToken));
        return records.AsList();
    }

    public async Task MarkReadyAsync(int id, ProcessedImage processed, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE image_media SET status = 'ready', content_hash = @ContentHash, width = @Width,
                height = @Height, variant_widths = @VariantWidths, bytes_total = @BytesTotal,
                attempts = 0, next_attempt_at = NULL, last_error = NULL
            WHERE id = @Id
            """,
            new
            {
                Id = id,
                processed.ContentHash,
                processed.Width,
                processed.Height,
                processed.VariantWidths,
                processed.BytesTotal
            },
            cancellationToken: cancellationToken));
    }

    public async Task MarkFailureAsync(int id, string error, bool transient, int maxAttempts,
        TimeSpan? retryAfter, int attempts, CancellationToken cancellationToken)
    {
        var decision = MediaRetryPolicy.Decide(attempts, maxAttempts, transient, retryAfter, DateTime.UtcNow);

        await using var connection = new MySqlConnection(_connectionString);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE image_media SET status = @Status, attempts = @Attempts, next_attempt_at = @NextAttemptAt,
                last_error = @Error
            WHERE id = @Id
            """,
            new
            {
                Id = id,
                Status = decision.Retry ? "pending" : "failed",
                decision.Attempts,
                decision.NextAttemptAt,
                Error = error.Length <= 500 ? error : error[..500]
            },
            cancellationToken: cancellationToken));
    }

    public async Task<ImageMediaSummary> GetSummaryAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var summary = await connection.QuerySingleAsync<ImageMediaSummary>(new CommandDefinition(
            """
            SELECT COALESCE(SUM(status = 'pending'), 0) AS pending,
                COALESCE(SUM(status = 'ready'), 0) AS ready,
                COALESCE(SUM(status = 'failed'), 0) AS failed,
                COALESCE(SUM(CASE WHEN status = 'ready' THEN bytes_total ELSE 0 END), 0) AS total_bytes
            FROM image_media
            """,
            cancellationToken: cancellationToken));
        var rows = await connection.QueryAsync<FailureRow>(new CommandDefinition(
            """
            SELECT m.source_url, m.attempts, m.last_error,
                GROUP_CONCAT(DISTINCT i.animal_id ORDER BY i.animal_id) AS animal_ids
            FROM image_media m
            LEFT JOIN animal_images i ON m.source_url = i.url COLLATE utf8mb4_bin
            WHERE m.status = 'failed'
            GROUP BY m.id, m.source_url, m.attempts, m.last_error, m.updated_at
            ORDER BY m.updated_at DESC, m.id DESC
            LIMIT 50
            """,
            cancellationToken: cancellationToken));
        summary.Failures = rows.Select(row => new ImageMediaFailure
        {
            SourceUrl = row.SourceUrl,
            Attempts = row.Attempts,
            LastError = row.LastError,
            AnimalIds = string.IsNullOrEmpty(row.AnimalIds)
                ? []
                : row.AnimalIds.Split(',').Select(int.Parse).ToArray()
        }).ToArray();
        return summary;
    }

    public async Task<int> RetryFailedAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        return await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE image_media SET status = 'pending', attempts = 0, next_attempt_at = NULL, last_error = NULL WHERE status = 'failed'",
            cancellationToken: cancellationToken));
    }

    private sealed class FailureRow
    {
        public string SourceUrl { get; set; } = string.Empty;
        public int Attempts { get; set; }
        public string? LastError { get; set; }
        public string? AnimalIds { get; set; }
    }
}