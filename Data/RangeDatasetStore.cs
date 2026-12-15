using AnimalDatabase.Api.Services;
using Dapper;
using Microsoft.Extensions.Caching.Memory;
using MySqlConnector;

namespace AnimalDatabase.Api.Data;

public sealed class RangeDatasetStore : IRangeDatasetStore
{
    private const string MetadataCacheKey = "range-dataset-metadata";
    private static readonly TimeSpan MetadataCacheDuration = TimeSpan.FromMinutes(3);
    private readonly string _connectionString;
    private readonly IMemoryCache _memoryCache;
    private readonly ILogger<RangeDatasetStore> _logger;

    public RangeDatasetStore(IConfiguration configuration, IMemoryCache memoryCache,
        ILogger<RangeDatasetStore> logger)
    {
        _connectionString = configuration.GetConnectionString("AnimalDatabase") ?? string.Empty;
        _memoryCache = memoryCache;
        _logger = logger;
    }

    public async Task<RangeDatasetLookupResult> FindByScientificNameAsync(string datasetKey, string scientificName,
        CancellationToken cancellationToken = default)
    {
        var nameKey = ScientificNameKey.Create(scientificName);
        if (nameKey is null)
        {
            return new RangeDatasetLookupResult(true, null);
        }

        try
        {
            await using var connection = new MySqlConnection(_connectionString);
            var rows = (await connection.QueryAsync<RangeDatasetCountryRow>(new CommandDefinition(
                "SELECT country_name AS CountryName, country_code AS CountryCode " +
                "FROM range_dataset_countries WHERE dataset_key = @DatasetKey AND name_key = @NameKey " +
                "ORDER BY country_name",
                new { DatasetKey = datasetKey, NameKey = nameKey }, cancellationToken: cancellationToken))).ToArray();
            if (rows.Length == 0)
            {
                _logger.LogWarning("Range dataset {DatasetKey} returned no species rows; skipping range data",
                    datasetKey);
                return new RangeDatasetLookupResult(true, null);
            }

            var metadata = await GetMetadataAsync(cancellationToken);
            if (!metadata.TryGetValue(datasetKey, out var dataset))
            {
                _logger.LogWarning("Range dataset metadata is missing for {DatasetKey}; skipping range data",
                    datasetKey);
                return new RangeDatasetLookupResult(false, null);
            }

            return new RangeDatasetLookupResult(true, new RangeDatasetMatch(datasetKey, dataset.DisplayName,
                dataset.SourceUrl, dataset.LicenceName,
                dataset.LicenceUrl, dataset.Citation, dataset.NonCommercialOnly,
                rows.Select(row => new RangeDatasetCountry(row.CountryName, row.CountryCode)).ToArray()));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Range dataset lookup failed ({ExceptionType}); skipping range data",
                exception.GetType().Name);
            return new RangeDatasetLookupResult(false, null);
        }
    }

    private async Task<IReadOnlyDictionary<string, RangeDatasetMetadata>> GetMetadataAsync(
        CancellationToken cancellationToken)
    {
        return await _memoryCache.GetOrCreateAsync(MetadataCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = MetadataCacheDuration;
            await using var connection = new MySqlConnection(_connectionString);
            var rows = await connection.QueryAsync<RangeDatasetMetadata>(new CommandDefinition(
                "SELECT dataset_key AS DatasetKey, display_name AS DisplayName, source_url AS SourceUrl, " +
                "citation AS Citation, licence_name AS LicenceName, licence_url AS LicenceUrl, " +
                "non_commercial_only AS NonCommercialOnly FROM trait_dataset WHERE dataset_key IN " +
                "('mdd', 'fishbase_range', 'sealifebase_range')",
                cancellationToken: cancellationToken));
            var datasets = rows.ToDictionary(row => row.DatasetKey, StringComparer.OrdinalIgnoreCase);
            if (datasets.Count == 0)
            {
                _logger.LogWarning("Range dataset metadata is empty; skipping range data");
            }

            return (IReadOnlyDictionary<string, RangeDatasetMetadata>)datasets;
        }) ?? new Dictionary<string, RangeDatasetMetadata>(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class RangeDatasetCountryRow
    {
        public string CountryName { get; set; } = string.Empty;
        public string? CountryCode { get; set; }
    }

    private sealed class RangeDatasetMetadata
    {
        public string DatasetKey { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string? SourceUrl { get; set; }
        public string? Citation { get; set; }
        public string? LicenceName { get; set; }
        public string? LicenceUrl { get; set; }
        public bool NonCommercialOnly { get; set; }
    }
}