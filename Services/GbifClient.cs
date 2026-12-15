using System.Text.Json;
using AnimalDatabase.Api.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Services;

public sealed record GbifRangeLookupResult(
    bool TaxonAccepted,
    IReadOnlyList<RangeSourceCountry> Countries,
    string? Detail,
    string? SourceUrl,
    bool UsedOccurrences);

public sealed record RangeSourceCountry(string Name, string? Code = null, bool? IsEndemic = null);

public sealed class GbifClient
{
    private static readonly string[] BasisOfRecordValues =
    [
        "HUMAN_OBSERVATION", "PRESERVED_SPECIMEN", "MATERIAL_SAMPLE", "OCCURRENCE"
    ];

    private static readonly string[] IntroducedMeans = ["INTRODUCED", "INVASIVE", "NATURALISED", "MANAGED"];
    private readonly int _cacheHours;
    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _memoryCache;

    public GbifClient(HttpClient httpClient, IMemoryCache memoryCache, IOptions<RangeSettings> settings)
    {
        _httpClient = httpClient;
        _memoryCache = memoryCache;
        _cacheHours = Math.Max(0, settings.Value.CacheHours);
    }

    public async Task<GbifRangeLookupResult?> FindRangeAsync(string scientificName, int minRecordsPerCountry,
        double minShare, CancellationToken cancellationToken = default)
    {
        var matchUri = $"v1/species/match?name={Uri.EscapeDataString(scientificName)}&kingdom=Animalia&strict=true";
        using var matchResponse = await _httpClient.GetAsync(matchUri, cancellationToken);
        if (!matchResponse.IsSuccessStatusCode)
        {
            throw new HttpRequestException("GBIF species matching failed.", null, matchResponse.StatusCode);
        }

        using var matchDocument = JsonDocument.Parse(await matchResponse.Content.ReadAsStringAsync(cancellationToken));
        if (!TryGetAcceptedUsageKey(matchDocument.RootElement, out var usageKey))
        {
            return new GbifRangeLookupResult(false, [], null, null, false);
        }

        var cacheKey = $"range-gbif:{usageKey}";
        if (_memoryCache.TryGetValue(cacheKey, out GbifRangeLookupResult? cached) && cached is not null)
        {
            return cached;
        }

        var sourceUrl = $"https://www.gbif.org/species/{usageKey}";
        var distributionUri = $"v1/species/{usageKey}/distributions?limit=300";
        using var distributionResponse = await _httpClient.GetAsync(distributionUri, cancellationToken);
        if (!distributionResponse.IsSuccessStatusCode)
        {
            throw new HttpRequestException("GBIF distribution lookup failed.", null, distributionResponse.StatusCode);
        }

        using var distributionDocument = JsonDocument.Parse(
            await distributionResponse.Content.ReadAsStringAsync(cancellationToken));
        var distributions = ParseDistributions(distributionDocument.RootElement);
        if (distributions.Count > 0)
        {
            var result = new GbifRangeLookupResult(true, distributions, "GBIF checklist distributions", sourceUrl,
                false);
            Cache(cacheKey, result);
            return result;
        }

        var totalUri = BuildOccurrenceUri(usageKey, []);
        using var totalResponse = await _httpClient.GetAsync(totalUri, cancellationToken);
        if (!totalResponse.IsSuccessStatusCode)
        {
            throw new HttpRequestException("GBIF occurrence lookup failed.", null, totalResponse.StatusCode);
        }

        using var totalDocument = JsonDocument.Parse(await totalResponse.Content.ReadAsStringAsync(cancellationToken));
        var totals = ParseCountryCounts(totalDocument.RootElement);

        var introducedUri = BuildOccurrenceUri(usageKey, IntroducedMeans);
        using var introducedResponse = await _httpClient.GetAsync(introducedUri, cancellationToken);
        if (!introducedResponse.IsSuccessStatusCode)
        {
            throw new HttpRequestException("GBIF occurrence lookup failed.", null, introducedResponse.StatusCode);
        }

        using var introducedDocument = JsonDocument.Parse(
            await introducedResponse.Content.ReadAsStringAsync(cancellationToken));
        var introduced = ParseCountryCounts(introducedDocument.RootElement);
        var totalRecords = totals.Values.Sum();
        var countries = totals
            .Where(item => item.Value >= minRecordsPerCountry && totalRecords > 0 &&
                           item.Value / (double)totalRecords >= minShare &&
                           introduced.GetValueOrDefault(item.Key) < item.Value / 2d)
            .Select(item => new RangeSourceCountry(item.Key, item.Key))
            .ToArray();
        var occurrenceResult = new GbifRangeLookupResult(true, countries,
            $"GBIF occurrences, wild records, min {minRecordsPerCountry} per country", sourceUrl, true);
        Cache(cacheKey, occurrenceResult);
        return occurrenceResult;
    }

    private static bool TryGetAcceptedUsageKey(JsonElement root, out int usageKey)
    {
        usageKey = 0;
        if (root.ValueKind != JsonValueKind.Object || !StringEquals(root, "matchType", "EXACT") ||
            !TryGetString(root, "status", out var status) ||
            (!status.Equals("ACCEPTED", StringComparison.OrdinalIgnoreCase) &&
             !status.Equals("SYNONYM", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (root.TryGetProperty("acceptedUsageKey", out var accepted) && accepted.ValueKind == JsonValueKind.Number &&
            accepted.TryGetInt32(out usageKey) && usageKey > 0)
        {
            return true;
        }

        return root.TryGetProperty("usageKey", out var usage) && usage.ValueKind == JsonValueKind.Number &&
               usage.TryGetInt32(out usageKey) && usageKey > 0;
    }

    private static List<RangeSourceCountry> ParseDistributions(JsonElement root)
    {
        var result = new List<RangeSourceCountry>();
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("results", out var records) ||
            records.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var record in records.EnumerateArray())
        {
            if (record.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (record.TryGetProperty("status", out var statusElement) &&
                statusElement.ValueKind is not JsonValueKind.Null and not JsonValueKind.String)
            {
                continue;
            }

            var status = GetString(record, "status")?.Trim();
            if (!string.IsNullOrWhiteSpace(status) &&
                !status.Equals("PRESENT", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (record.TryGetProperty("establishmentMeans", out var establishmentMeansElement) &&
                establishmentMeansElement.ValueKind is not JsonValueKind.Null and not JsonValueKind.String)
            {
                continue;
            }

            var establishmentMeans = GetString(record, "establishmentMeans")?.Trim();
            if (!string.IsNullOrWhiteSpace(establishmentMeans) &&
                !establishmentMeans.Equals("NATIVE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var code = GetString(record, "locationId")?.Trim();
            var name = GetString(record, "locality")?.Trim();
            if (!RangeCountryCatalog.TryResolve(code, name, out var country))
            {
                continue;
            }

            result.Add(new RangeSourceCountry(country.Name, country.Code));
        }

        return result;
    }

    private static Dictionary<string, int> ParseCountryCounts(JsonElement root)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("facets", out var facets) ||
            facets.ValueKind != JsonValueKind.Array)
        {
            return counts;
        }

        foreach (var facet in facets.EnumerateArray())
        {
            if (facet.ValueKind != JsonValueKind.Object || !facet.TryGetProperty("counts", out var items) ||
                items.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && GetString(item, "name") is { } name &&
                    item.TryGetProperty("count", out var count) && count.TryGetInt32(out var parsedCount))
                {
                    counts[name] = parsedCount;
                }
            }
        }

        return counts;
    }

    private static string BuildOccurrenceUri(int usageKey, IReadOnlyList<string> establishmentMeans)
    {
        var query = new List<string>
        {
            $"taxonKey={usageKey}", "limit=0", "facet=country", "facetLimit=300", "hasCoordinate=true",
            "hasGeospatialIssue=false", "occurrenceStatus=PRESENT"
        };
        query.AddRange(BasisOfRecordValues.Select(value => $"basisOfRecord={Uri.EscapeDataString(value)}"));
        query.AddRange(establishmentMeans.Select(value => $"establishmentMeans={Uri.EscapeDataString(value)}"));
        return "v1/occurrence/search?" + string.Join('&', query);
    }


    private static bool StringEquals(JsonElement element, string property, string expected)
    {
        return TryGetString(element, property, out var value) &&
               value.Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetString(JsonElement element, string property, out string value)
    {
        value = string.Empty;
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var field) ||
            field.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = field.GetString() ?? string.Empty;
        return value.Length > 0;
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private void Cache(string key, GbifRangeLookupResult value)
    {
        if (_cacheHours > 0)
        {
            _memoryCache.Set(key, value, TimeSpan.FromHours(_cacheHours));
        }
    }
}