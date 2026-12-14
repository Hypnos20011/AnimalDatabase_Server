using AnimalDatabase.Api.Services;
using Dapper;
using Microsoft.Extensions.Caching.Memory;
using MySqlConnector;

namespace AnimalDatabase.Api.Data;

public sealed class TraitDatasetStore : ITraitDatasetStore
{
    private const string MetadataCacheKey = "trusted-trait-dataset-metadata";
    private static readonly TimeSpan MetadataCacheDuration = TimeSpan.FromMinutes(3);
    private readonly string _connectionString;
    private readonly IMemoryCache _memoryCache;
    private readonly ILogger<TraitDatasetStore> _logger;

    public TraitDatasetStore(IConfiguration configuration, IMemoryCache memoryCache,
        ILogger<TraitDatasetStore> logger)
    {
        _connectionString = configuration.GetConnectionString("AnimalDatabase") ?? string.Empty;
        _memoryCache = memoryCache;
        _logger = logger;
    }

    public async Task<IReadOnlyList<TraitDatasetMatch>> FindByScientificNameAsync(string scientificName,
        CancellationToken cancellationToken = default)
    {
        var nameKey = ScientificNameKey.Create(scientificName);
        if (nameKey is null)
        {
            return [];
        }

        try
        {
            await using var connection = new MySqlConnection(_connectionString);
            var species = await connection.QueryAsync<TraitDatasetSpecies>(new CommandDefinition(
                "SELECT dataset_key AS DatasetKey, length_mm AS LengthMm, length_kind AS LengthKind, " +
                "mass_g AS MassGrams, mass_kind AS MassKind, lifespan_months AS LifespanMonths, " +
                "lifespan_origin AS LifespanOrigin, data_quality AS DataQuality " +
                "FROM trait_dataset_species WHERE name_key = @NameKey",
                new { NameKey = nameKey }, cancellationToken: cancellationToken));
            var metadata = await GetMetadataAsync(cancellationToken);
            return species
                .Where(row => metadata.ContainsKey(row.DatasetKey))
                .Select(row =>
                {
                    var dataset = metadata[row.DatasetKey];
                    return new TraitDatasetMatch
                    {
                        DatasetKey = row.DatasetKey,
                        Label = dataset.DisplayName,
                        SourceUrl = dataset.SourceUrl,
                        LicenceName = dataset.LicenceName,
                        LicenceUrl = dataset.LicenceUrl,
                        Citation = dataset.Citation,
                        NonCommercialOnly = dataset.NonCommercialOnly,
                        LengthMm = row.LengthMm,
                        LengthKind = row.LengthKind,
                        MassGrams = row.MassGrams,
                        MassKind = row.MassKind,
                        LifespanMonths = row.LifespanMonths,
                        LifespanOrigin = row.LifespanOrigin,
                        DataQuality = row.DataQuality
                    };
                })
                .ToArray();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            LogLookupFailure(exception);
            return [];
        }
    }

    public async Task<bool> ContainsDatasetAsync(string datasetKey, CancellationToken cancellationToken = default)
    {
        try
        {
            var metadata = await GetMetadataAsync(cancellationToken);
            return metadata.ContainsKey(datasetKey);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            LogLookupFailure(exception);
            return false;
        }
    }

    private async Task<IReadOnlyDictionary<string, TraitDatasetMetadata>> GetMetadataAsync(
        CancellationToken cancellationToken)
    {
        return await _memoryCache.GetOrCreateAsync(MetadataCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = MetadataCacheDuration;
            await using var connection = new MySqlConnection(_connectionString);
            var rows = await connection.QueryAsync<TraitDatasetMetadata>(new CommandDefinition(
                "SELECT dataset_key AS DatasetKey, display_name AS DisplayName, source_url AS SourceUrl, " +
                "citation AS Citation, licence_name AS LicenceName, licence_url AS LicenceUrl, " +
                "non_commercial_only AS NonCommercialOnly FROM trait_dataset",
                cancellationToken: cancellationToken));
            var datasets = rows.ToDictionary(row => row.DatasetKey, StringComparer.OrdinalIgnoreCase);
            if (datasets.Count == 0)
            {
                _logger.LogWarning("Trusted dataset metadata is empty; skipping trusted dataset values");
            }

            return (IReadOnlyDictionary<string, TraitDatasetMetadata>)datasets;
        }) ?? new Dictionary<string, TraitDatasetMetadata>(StringComparer.OrdinalIgnoreCase);
    }

    private void LogLookupFailure(Exception exception)
    {
        _logger.LogWarning("Trusted dataset lookup failed ({ExceptionType}); skipping trusted datasets",
            exception.GetType().Name);
    }

    private sealed class TraitDatasetSpecies
    {
        public string DatasetKey { get; set; } = string.Empty;
        public decimal? LengthMm { get; set; }
        public string? LengthKind { get; set; }
        public decimal? MassGrams { get; set; }
        public string? MassKind { get; set; }
        public decimal? LifespanMonths { get; set; }
        public string? LifespanOrigin { get; set; }
        public string? DataQuality { get; set; }
    }

    private sealed class TraitDatasetMetadata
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