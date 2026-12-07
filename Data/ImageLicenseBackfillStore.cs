using AnimalDatabase.Api.Models;
using Dapper;
using MySqlConnector;

namespace AnimalDatabase.Api.Data;

public sealed class ImageLicenseBackfillStore : IImageLicenseBackfillStore
{
    private readonly string _connectionString;

    public ImageLicenseBackfillStore(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("AnimalDatabase") ?? string.Empty;
    }

    public async Task<IReadOnlyList<ImageLicenseBackfillPhoto>> GetMissingLicensePhotosAsync(
        CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        var rows = await connection.QueryAsync<ImageLicenseBackfillPhoto>(new CommandDefinition(
            "SELECT id, url, attribution, license_name, license_url FROM animal_images " +
            "WHERE license_name IS NULL OR license_name = '' OR license_url IS NULL OR license_url = '' " +
            "ORDER BY id",
            cancellationToken: cancellationToken));
        return rows.AsList();
    }

    public async Task UpdateLicenseFieldsAsync(int id, string? licenseName, string? licenseUrl,
        string? attribution, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE animal_images SET " +
            "attribution = CASE WHEN @Attribution IS NULL THEN attribution ELSE @Attribution END, " +
            "license_name = CASE WHEN license_name IS NULL OR license_name = '' THEN @LicenseName ELSE license_name END, " +
            "license_url = CASE WHEN license_url IS NULL OR license_url = '' THEN @LicenseUrl ELSE license_url END " +
            "WHERE id = @Id",
            new { Id = id, LicenseName = licenseName, LicenseUrl = licenseUrl, Attribution = attribution },
            cancellationToken: cancellationToken));
    }

    public async Task<int> CountMissingLicensesAsync(CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(_connectionString);
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM animal_images " +
            "WHERE license_name IS NULL OR license_name = '' OR license_url IS NULL OR license_url = ''",
            cancellationToken: cancellationToken));
    }
}