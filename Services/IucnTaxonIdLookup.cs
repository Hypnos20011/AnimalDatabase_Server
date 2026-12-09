using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Services;

public sealed record IucnTaxonIdInput(int Id, string? ScientificName, string? CommonName);

public sealed record IucnTaxonIdReportItem(
    int AnimalId,
    string? ScientificName,
    string? CommonName,
    int? IucnTaxonId,
    string Status,
    IReadOnlyList<string> AmbiguousWikidataItems,
    string? Detail);

public sealed record IucnTaxonIdBackfillResult(string Sql, IReadOnlyList<IucnTaxonIdReportItem> Report);

public sealed class IucnTaxonIdLookup
{
    private const string UserAgent =
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)";

    private const string SpeciesRank = "Q7432";
    private readonly HttpClient _http;
    private readonly TimeSpan _requestDelay;
    private DateTimeOffset? _lastRequestTime;

    public IucnTaxonIdLookup(HttpClient http, TimeSpan? requestDelay = null)
    {
        _http = http;
        _requestDelay = requestDelay ?? TimeSpan.FromSeconds(1);
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        }
    }

    public async Task<IucnTaxonIdBackfillResult> GenerateAsync(
        IReadOnlyList<IucnTaxonIdInput> animals,
        bool checkUrls = false,
        CancellationToken cancellationToken = default)
    {
        var updates = new List<string>();
        var report = new List<IucnTaxonIdReportItem>();

        foreach (var animal in animals)
        {
            if (animal.Id <= 0)
            {
                report.Add(CreateReport(animal, null, "invalid-animal-id", [], "Animal IDs must be positive."));
                continue;
            }

            var searchName = !string.IsNullOrWhiteSpace(animal.ScientificName)
                ? animal.ScientificName.Trim()
                : animal.CommonName?.Trim();
            if (string.IsNullOrWhiteSpace(searchName))
            {
                report.Add(CreateReport(animal, null, "missing-name", [], "Neither name is available."));
                continue;
            }

            var (taxonId, ambiguousItems) = await FindByWikidataAsync(searchName, cancellationToken);
            taxonId ??= await FindByWikipediaAsync(searchName, cancellationToken);
            if (taxonId is null)
            {
                report.Add(CreateReport(animal, null, "missing-p627", ambiguousItems, null));
                continue;
            }

            if (checkUrls)
            {
                var (isValid, status, detail) = await CheckIucnUrlAsync(taxonId.Value, cancellationToken);
                if (!isValid)
                {
                    report.Add(CreateReport(animal, taxonId, status, ambiguousItems, detail));
                    continue;
                }
            }

            updates.Add(
                $"UPDATE animals SET iucn_taxon_id = {taxonId.Value.ToString(CultureInfo.InvariantCulture)} WHERE id = {animal.Id.ToString(CultureInfo.InvariantCulture)} AND iucn_taxon_id IS NULL;");
            report.Add(CreateReport(animal, taxonId, "updated", ambiguousItems, null));
        }

        var sql = updates.Count == 0 ? string.Empty : string.Join(Environment.NewLine, updates) + Environment.NewLine;
        return new IucnTaxonIdBackfillResult(sql, report);
    }

    private async Task<(int? TaxonId, IReadOnlyList<string> AmbiguousItems)> FindByWikidataAsync(
        string scientificName,
        CancellationToken cancellationToken)
    {
        var query =
            $"SELECT DISTINCT ?item ?rank ?taxonId WHERE {{ ?item wdt:P225 \"{EscapeSparql(scientificName)}\" . OPTIONAL {{ ?item wdt:P105 ?rank . }} OPTIONAL {{ ?item wdt:P627 ?taxonId . }} }}";
        using var document = await GetJsonAsync(
            $"https://query.wikidata.org/sparql?format=json&query={Uri.EscapeDataString(query)}",
            cancellationToken);
        if (document is null
            || !document.RootElement.TryGetProperty("results", out var results)
            || !results.TryGetProperty("bindings", out var bindings)
            || bindings.ValueKind != JsonValueKind.Array)
        {
            return (null, []);
        }

        var candidates = new List<WikidataCandidate>();
        foreach (var binding in bindings.EnumerateArray())
        {
            var itemUrl = GetBindingValue(binding, "item");
            var itemId = itemUrl is null ? null : Regex.Match(itemUrl, @"(?:^|/)(Q\d+)$").Groups[1].Value;
            if (string.IsNullOrEmpty(itemId))
            {
                continue;
            }

            var rank = GetBindingValue(binding, "rank")?.Split('/').Last();
            var taxonId = ParsePositiveInt(GetBindingValue(binding, "taxonId"));
            candidates.Add(new WikidataCandidate(itemId, rank == SpeciesRank, taxonId));
        }

        var grouped = candidates
            .GroupBy(candidate => candidate.ItemId, StringComparer.Ordinal)
            .Select(group => new WikidataCandidate(
                group.Key,
                group.Any(candidate => candidate.IsSpecies),
                group.Select(candidate => candidate.TaxonId).FirstOrDefault(id => id is not null)))
            .ToList();
        var ambiguousItems = grouped.Count > 1
            ? grouped.Select(candidate => candidate.ItemId).Order(StringComparer.Ordinal).ToList()
            : [];
        var selected = grouped
            .Where(candidate => candidate.TaxonId is not null)
            .OrderByDescending(candidate => candidate.IsSpecies)
            .FirstOrDefault();
        return (selected?.TaxonId, ambiguousItems);
    }

    private async Task<int?> FindByWikipediaAsync(string name, CancellationToken cancellationToken)
    {
        var searchUrl =
            "https://en.wikipedia.org/w/api.php?action=query&generator=search&gsrlimit=8&gsrnamespace=0&prop=pageprops&ppprop=disambiguation&format=json&formatversion=2&gsrsearch="
            + Uri.EscapeDataString(name);
        using var search = await GetJsonAsync(searchUrl, cancellationToken);
        if (search is null
            || !search.RootElement.TryGetProperty("query", out var query)
            || !query.TryGetProperty("pages", out var pages)
            || pages.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var titles = pages.EnumerateArray()
            .Where(page => !(page.TryGetProperty("pageprops", out var props)
                             && props.TryGetProperty("disambiguation", out _)))
            .OrderBy(page => GetInt(page, "index"))
            .Select(page => GetString(page, "title"))
            .Where(title => !string.IsNullOrWhiteSpace(title))
            .Select(title => title!)
            .ToList();
        var title = titles.FirstOrDefault(candidate => candidate.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?? titles.FirstOrDefault();
        if (title is null)
        {
            return null;
        }

        var encodedTitle = Uri.EscapeDataString(title.Replace(' ', '_'));
        using var summary = await GetJsonAsync(
            $"https://en.wikipedia.org/api/rest_v1/page/summary/{encodedTitle}", cancellationToken);
        var itemId = summary is null ? null : GetString(summary.RootElement, "wikibase_item");
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return null;
        }

        var claimsUrl = "https://www.wikidata.org/w/api.php?action=wbgetentities&props=claims&format=json&ids="
                        + Uri.EscapeDataString(itemId);
        using var entity = await GetJsonAsync(claimsUrl, cancellationToken);
        if (entity is null
            || !entity.RootElement.TryGetProperty("entities", out var entities)
            || !entities.TryGetProperty(itemId, out var item)
            || !item.TryGetProperty("claims", out var claims)
            || !claims.TryGetProperty("P627", out var values)
            || values.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var claim in values.EnumerateArray())
        {
            if (GetString(claim, "rank") == "deprecated"
                || !claim.TryGetProperty("mainsnak", out var mainsnak)
                || !mainsnak.TryGetProperty("datavalue", out var dataValue)
                || !dataValue.TryGetProperty("value", out var value)
                || value.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            return ParsePositiveInt(value.GetString());
        }

        return null;
    }

    private async Task<(bool IsValid, string Status, string? Detail)> CheckIucnUrlAsync(
        int taxonId,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, $"https://www.iucnredlist.org/species/{taxonId}");
        try
        {
            using var response = await SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return (true, "url-checked", null);
            }

            return response.StatusCode == HttpStatusCode.NotFound
                ? (false, "skipped-iucn-404", "The IUCN species URL returned 404.")
                : (false, "skipped-iucn-http-error", $"The IUCN species URL returned HTTP {(int)response.StatusCode}.");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            return (false, "skipped-iucn-request-error", exception.GetType().Name);
        }
    }

    private async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        try
        {
            using var response = await SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (_lastRequestTime is { } lastRequestTime)
        {
            var remainingDelay = _requestDelay - (DateTimeOffset.UtcNow - lastRequestTime);
            if (remainingDelay > TimeSpan.Zero)
            {
                await Task.Delay(remainingDelay, cancellationToken);
            }
        }

        _lastRequestTime = DateTimeOffset.UtcNow;
        return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }

    private static IucnTaxonIdReportItem CreateReport(
        IucnTaxonIdInput animal,
        int? taxonId,
        string status,
        IReadOnlyList<string> ambiguousItems,
        string? detail)
    {
        return new IucnTaxonIdReportItem(
            animal.Id,
            animal.ScientificName,
            animal.CommonName,
            taxonId,
            status,
            ambiguousItems,
            detail);
    }

    private static int? ParsePositiveInt(string? value)
    {
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : null;
    }

    private static string EscapeSparql(string value)
    {
        var escaped = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            escaped.Append(character switch
            {
                '\\' => "\\\\",
                '"' => "\\\"",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ => character.ToString()
            });
        }

        return escaped.ToString();
    }

    private static string? GetBindingValue(JsonElement binding, string key)
    {
        return binding.TryGetProperty(key, out var value) ? GetString(value, "value") : null;
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(property, out var value)
               && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static int GetInt(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(property, out var value)
               && value.ValueKind == JsonValueKind.Number
               && value.TryGetInt32(out var number)
            ? number
            : int.MaxValue;
    }

    private sealed record WikidataCandidate(string ItemId, bool IsSpecies, int? TaxonId);
}