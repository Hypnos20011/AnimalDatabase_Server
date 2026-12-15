using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Services;

public sealed record WormsDistribution(string? Locality, string? HigherGeography, string? EstablishmentMeans);

public sealed record WormsLookupResult(bool Found, IReadOnlyList<WormsDistribution> Distributions);

public sealed class WormsClient
{
    private readonly int _cacheHours;
    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _memoryCache;

    public WormsClient(HttpClient httpClient, IMemoryCache memoryCache, IOptions<RangeSettings> settings)
    {
        _httpClient = httpClient;
        _memoryCache = memoryCache;
        _cacheHours = Math.Max(0, settings.Value.CacheHours);
    }

    public async Task<WormsLookupResult> GetDistributionsAsync(string scientificName,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"range-worms:{scientificName.Trim().ToLowerInvariant()}";
        if (_memoryCache.TryGetValue(cacheKey, out WormsLookupResult? cached) && cached is not null)
        {
            return cached;
        }

        var nameUrl = $"AphiaRecordsByName/{Uri.EscapeDataString(scientificName)}?like=false&marine_only=true";
        using var nameResponse = await _httpClient.GetAsync(nameUrl, cancellationToken);
        if (!nameResponse.IsSuccessStatusCode)
        {
            throw new HttpRequestException("WoRMS name lookup failed.", null, nameResponse.StatusCode);
        }

        using var nameDocument = JsonDocument.Parse(await nameResponse.Content.ReadAsStringAsync(cancellationToken));
        var aphiaId = FindAcceptedAphiaId(nameDocument.RootElement);
        if (aphiaId is null)
        {
            var noMatch = new WormsLookupResult(false, []);
            Cache(cacheKey, noMatch);
            return noMatch;
        }

        using var distributionResponse = await _httpClient.GetAsync(
            $"AphiaDistributionsByAphiaID/{aphiaId.Value}", cancellationToken);
        if (!distributionResponse.IsSuccessStatusCode)
        {
            throw new HttpRequestException("WoRMS distribution lookup failed.", null,
                distributionResponse.StatusCode);
        }

        using var distributionDocument = JsonDocument.Parse(
            await distributionResponse.Content.ReadAsStringAsync(cancellationToken));
        var distributions = new List<WormsDistribution>();
        if (distributionDocument.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var distribution in distributionDocument.RootElement.EnumerateArray())
            {
                if (distribution.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                distributions.Add(new WormsDistribution(GetString(distribution, "locality"),
                    GetString(distribution, "higherGeography"), GetString(distribution, "establishmentMeans")));
            }
        }

        var result = new WormsLookupResult(true, distributions);
        Cache(cacheKey, result);
        return result;
    }

    private static int? FindAcceptedAphiaId(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var record in root.EnumerateArray())
        {
            if (record.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var status = GetString(record, "status");
            var accepted = string.Equals(status, "accepted", StringComparison.OrdinalIgnoreCase) ||
                           (record.TryGetProperty("isAccepted", out var acceptedElement) &&
                            acceptedElement.ValueKind == JsonValueKind.True);
            if (!accepted)
            {
                continue;
            }

            if (record.TryGetProperty("valid_AphiaID", out var idElement) &&
                idElement.ValueKind == JsonValueKind.Number && idElement.TryGetInt32(out var id) && id > 0)
            {
                return id;
            }
        }

        return null;
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private void Cache(string key, WormsLookupResult value)
    {
        if (_cacheHours > 0)
        {
            _memoryCache.Set(key, value, TimeSpan.FromHours(_cacheHours));
        }
    }
}