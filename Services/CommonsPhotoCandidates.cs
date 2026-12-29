using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using Microsoft.Extensions.Caching.Memory;

namespace AnimalDatabase.Api.Services;

public sealed record CommonsPhotoCandidate(
    string FileName,
    string Title,
    string Url,
    string? ThumbnailUrl,
    int Width,
    int Height,
    string? Attribution,
    string? SourcePageUrl,
    string LicenseName,
    string? LicenseUrl,
    string? LicenseId,
    UsedOnAnimal? UsedOnAnimal);

public sealed record CommonsCandidatesHidden(int Licence, int NotPhoto);

public sealed record CommonsPhotoCandidatesResponse(
    string? Category,
    string? CategoryUrl,
    bool CategoryFound,
    string? CategorySource,
    int SubcategoryCount,
    int TotalFiles,
    IReadOnlyList<CommonsPhotoCandidate> Candidates,
    string? NextCursor,
    CommonsCandidatesHidden Hidden)
{
    public string Source { get; init; } = "commons";
}

public interface IPhotoCandidateProvider
{
    string Source { get; }

    Task<CommonsPhotoCandidatesResponse> GetAsync(string scientificName, string? cursor, int? animalId, Role? viewer,
        CancellationToken cancellationToken = default);
}

public interface ICommonsPhotoCandidates : IPhotoCandidateProvider
{
}

public sealed class CommonsPhotoCandidates : ICommonsPhotoCandidates
{
    public const string UpstreamUnavailableMessage = "Wikimedia Commons is busy right now. Try again in a minute.";
    public const string InvalidCursorMessage = "That page of photos is no longer valid. Search again.";

    private const string UserAgent =
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)";

    private const string WikidataSpeciesRank = "Q7432";
    private const int CandidateTarget = 12;
    private const int MaxUpstreamPages = 3;
    private static readonly TimeSpan FoundCategoryTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan MissingCategoryTtl = TimeSpan.FromHours(1);
    private static readonly TimeSpan CandidatePageTtl = TimeSpan.FromMinutes(10);
    private static readonly byte[] CursorSigningKey = RandomNumberGenerator.GetBytes(32);
    private static readonly Regex ScientificNamePattern = new(@"^[\p{L} .×-]+$", RegexOptions.CultureInvariant);

    private static readonly Regex NameHintPattern = new(
        @"\b(distribution|range\s+map|locator|diagram|chart|logo|icon|flag|coat\s+of\s+arms|skull|footprint|tracks|scat|map\s+of|bhl\d+|page\s+\d+)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions CursorJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IMemoryCache _cache;
    private readonly HttpClient _http;
    private readonly ILogger<CommonsPhotoCandidates> _logger;
    private readonly IAnimalRepository _repository;
    private readonly SemaphoreSlim _requestGate = new(2, 2);
    private readonly TimeProvider _timeProvider;

    public CommonsPhotoCandidates(HttpClient http, IMemoryCache cache, IAnimalRepository repository,
        ILogger<CommonsPhotoCandidates> logger, TimeProvider? timeProvider = null)
    {
        _http = http;
        _cache = cache;
        _repository = repository;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        }
    }

    public string Source => "commons";

    public async Task<CommonsPhotoCandidatesResponse> GetAsync(string scientificName, string? cursor, int? animalId,
        Role? viewer, CancellationToken cancellationToken = default)
    {
        if (!TryNormalizeScientificName(scientificName, out var normalizedName))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, "Enter a scientific name first.");
        }

        CursorState? cursorState = null;
        if (cursor is not null && !TryReadCursor(cursor, normalizedName, out cursorState))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, InvalidCursorMessage);
        }

        await _requestGate.WaitAsync(cancellationToken);
        try
        {
            var category = await ResolveCategoryAsync(normalizedName, cancellationToken);
            if (!category.Found)
            {
                if (cursorState is not null)
                {
                    throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, InvalidCursorMessage);
                }

                return NotFoundResponse();
            }

            if (cursorState is not null && !string.Equals(cursorState.CategoryHash,
                    Hash(category.Category!.ToLowerInvariant()),
                    StringComparison.Ordinal))
            {
                throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, InvalidCursorMessage);
            }

            var accepted = new List<CommonsPhotoCandidate>();
            var hiddenLicence = 0;
            var hiddenNotPhoto = 0;
            var nextContinue = cursorState?.Continue;
            var nextGcmContinue = cursorState?.GcmContinue;
            var exhausted = false;
            var fetchedPages = 0;

            while (fetchedPages < MaxUpstreamPages && accepted.Count < CandidateTarget && !exhausted)
            {
                var page = await GetCandidatePageAsync(category.Category!, nextContinue, nextGcmContinue,
                    cancellationToken);
                fetchedPages++;
                accepted.AddRange(page.Candidates);
                hiddenLicence += page.HiddenLicence;
                hiddenNotPhoto += page.HiddenNotPhoto;
                nextContinue = page.Continue;
                nextGcmContinue = page.GcmContinue;
                exhausted = nextContinue is null && nextGcmContinue is null;
            }

            var keys = accepted.SelectMany(candidate => AnimalImageIdentity.Keys(candidate.Url))
                .ToHashSet(StringComparer.Ordinal);
            var usages = keys.Count == 0
                ? new Dictionary<string, UsedOnAnimal>()
                : await _repository.FindUsedImagesAsync(keys, viewer, animalId, cancellationToken);
            var candidates = accepted.Select(candidate => candidate with
            {
                UsedOnAnimal = AnimalImageIdentity.Keys(candidate.Url)
                    .Select(key => usages.GetValueOrDefault(key))
                    .FirstOrDefault(usage => usage is not null)
            }).ToArray();
            var nextCursor = exhausted
                ? null
                : CreateCursor(normalizedName, category.Category!, nextContinue, nextGcmContinue);

            return new CommonsPhotoCandidatesResponse(category.Category,
                CategoryUrl(category.Category!), true, category.Source, category.SubcategoryCount, category.TotalFiles,
                candidates, nextCursor, new CommonsCandidatesHidden(hiddenLicence, hiddenNotPhoto));
        }
        finally
        {
            _requestGate.Release();
        }
    }

    private async Task<CategoryResolution> ResolveCategoryAsync(string scientificName,
        CancellationToken cancellationToken)
    {
        var cacheKey = "commons-category:" + scientificName.ToLowerInvariant();
        var cached = GetCached<CategoryResolution>(cacheKey);
        if (cached is not null)
        {
            return cached;
        }

        var category = await FindWikidataCategoryAsync(scientificName, cancellationToken);
        if (category is not null)
        {
            var info = await GetCategoryInfoAsync(category, cancellationToken);
            if (info is not null)
            {
                return CacheCategory(cacheKey, info with { Source = "wikidata" }, FoundCategoryTtl);
            }
        }

        var titleInfo = await GetCategoryInfoAsync(scientificName, cancellationToken);
        if (titleInfo is not null)
        {
            return CacheCategory(cacheKey, titleInfo with { Source = "commons-title" }, FoundCategoryTtl);
        }

        var searchedTitle = await FindExactCommonsCategoryAsync(scientificName, cancellationToken);
        if (searchedTitle is not null)
        {
            var searchInfo = await GetCategoryInfoAsync(searchedTitle, cancellationToken);
            if (searchInfo is not null)
            {
                return CacheCategory(cacheKey, searchInfo with { Source = "commons-search" }, FoundCategoryTtl);
            }
        }

        return CacheCategory(cacheKey, new CategoryResolution(false, null, null, 0, 0), MissingCategoryTtl);
    }

    private CategoryResolution CacheCategory(string key, CategoryResolution resolution, TimeSpan ttl)
    {
        SetCached(key, resolution, ttl);
        return resolution;
    }

    private async Task<string?> FindWikidataCategoryAsync(string scientificName, CancellationToken cancellationToken)
    {
        var escapedName = scientificName.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
        var sparql =
            $"SELECT DISTINCT ?item ?rank ?category WHERE {{ ?item wdt:P225 \"{escapedName}\" . OPTIONAL {{ ?item wdt:P105 ?rank . }} OPTIONAL {{ ?item wdt:P373 ?category . }} }}";
        var uri = new Uri("https://query.wikidata.org/sparql?" + BuildQuery(
            ("format", "json"), ("query", sparql)));
        using var document = await GetJsonAsync(uri, cancellationToken);
        if (!document.RootElement.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Object
            || !results.TryGetProperty("bindings", out var bindings)
            || bindings.ValueKind != JsonValueKind.Array)
        {
            throw UpstreamFailure();
        }

        var candidates = new List<WikidataCategory>();
        foreach (var binding in bindings.EnumerateArray())
        {
            var item = BindingValue(binding, "item");
            var category = BindingValue(binding, "category");
            if (item is null || string.IsNullOrWhiteSpace(category))
            {
                continue;
            }

            var rank = BindingValue(binding, "rank")?.Split('/').Last();
            candidates.Add(new WikidataCategory(item, rank == WikidataSpeciesRank, NormalizeCategory(category)));
        }

        var distinct = candidates.OrderBy(candidate => candidate.Item, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Category, StringComparer.Ordinal)
            .GroupBy(candidate => candidate.Item, StringComparer.Ordinal)
            .SelectMany(group => group.GroupBy(candidate => candidate.Category, StringComparer.Ordinal)
                .Select(categoryGroup => new WikidataCategory(group.Key,
                    categoryGroup.Any(candidate => candidate.IsSpecies),
                    categoryGroup.Key)))
            .ToList();
        var categories = distinct.Select(candidate => candidate.Category).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (categories.Length > 1)
        {
            _logger.LogInformation("Multiple Wikidata Commons categories found for scientific name {ScientificName}",
                scientificName);
        }

        return distinct.OrderByDescending(candidate => candidate.IsSpecies)
            .ThenBy(candidate => candidate.Item, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Category, StringComparer.Ordinal)
            .Select(candidate => candidate.Category)
            .FirstOrDefault();
    }

    private async Task<CategoryResolution?> GetCategoryInfoAsync(string category, CancellationToken cancellationToken)
    {
        var title = "Category:" + NormalizeCategory(category);
        var uri = CommonsApiUri(BuildQuery(
            ("action", "query"),
            ("prop", "categoryinfo"),
            ("titles", title),
            ("redirects", "1"),
            ("format", "json"),
            ("formatversion", "2"),
            ("maxlag", "5")));
        using var document = await GetJsonAsync(uri, cancellationToken);
        if (!document.RootElement.TryGetProperty("query", out var query)
            || query.ValueKind != JsonValueKind.Object
            || !query.TryGetProperty("pages", out var pages)
            || pages.ValueKind != JsonValueKind.Array)
        {
            throw UpstreamFailure();
        }

        if (pages.GetArrayLength() == 0)
        {
            return null;
        }

        var page = pages[0];
        if (page.ValueKind != JsonValueKind.Object)
        {
            throw UpstreamFailure();
        }

        if (page.TryGetProperty("missing", out _))
        {
            return null;
        }

        if (!TryGetString(page, "title", out var resolvedTitle)
            || !page.TryGetProperty("categoryinfo", out var categoryInfo)
            || categoryInfo.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new CategoryResolution(true, NormalizeCategory(resolvedTitle), null,
            GetInt(categoryInfo, "subcats"), GetInt(categoryInfo, "files"));
    }

    private async Task<string?> FindExactCommonsCategoryAsync(string scientificName,
        CancellationToken cancellationToken)
    {
        var uri = CommonsApiUri(BuildQuery(
            ("action", "query"),
            ("list", "search"),
            ("srnamespace", "14"),
            ("srsearch", "\"" + scientificName + "\""),
            ("srlimit", "50"),
            ("format", "json"),
            ("formatversion", "2"),
            ("maxlag", "5")));
        using var document = await GetJsonAsync(uri, cancellationToken);
        if (!document.RootElement.TryGetProperty("query", out var query)
            || query.ValueKind != JsonValueKind.Object
            || !query.TryGetProperty("search", out var search)
            || search.ValueKind != JsonValueKind.Array)
        {
            throw UpstreamFailure();
        }

        var expected = "Category:" + scientificName.Replace('_', ' ');
        return search.EnumerateArray()
            .Select(item => TryGetString(item, "title", out var title) ? title : null)
            .FirstOrDefault(title => title is not null
                                     && title.Replace('_', ' ').Equals(expected, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<CandidatePage> GetCandidatePageAsync(string category, string? continuation,
        string? categoryContinuation, CancellationToken cancellationToken)
    {
        var cacheKey = "commons-page:" + category.ToLowerInvariant() + ":" + continuation + ":" + categoryContinuation;
        var cached = GetCached<CandidatePage>(cacheKey);
        if (cached is not null)
        {
            return cached;
        }

        var parameters = new List<(string Key, string Value)>
        {
            ("action", "query"),
            ("generator", "categorymembers"),
            ("gcmtitle", "Category:" + category),
            ("gcmtype", "file"),
            ("gcmlimit", "50"),
            ("prop", "imageinfo"),
            ("iiprop", "url|size|mime|extmetadata"),
            ("iiurlwidth", "320"),
            ("iiextmetadatafilter",
                "ImageDescription|ObjectName|Categories|DateTimeOriginal|Artist|LicenseShortName|LicenseUrl"),
            ("iiextmetadatalanguage", "en"),
            ("format", "json"),
            ("formatversion", "2"),
            ("maxlag", "5")
        };
        if (continuation is not null)
        {
            parameters.Add(("continue", continuation));
        }

        if (categoryContinuation is not null)
        {
            parameters.Add(("gcmcontinue", categoryContinuation));
        }

        using var document = await GetJsonAsync(CommonsApiUri(BuildQuery(parameters.ToArray())), cancellationToken);
        if (!document.RootElement.TryGetProperty("query", out var query)
            || query.ValueKind != JsonValueKind.Object
            || !query.TryGetProperty("pages", out var pages)
            || pages.ValueKind != JsonValueKind.Array)
        {
            throw UpstreamFailure();
        }

        var candidates = new List<CommonsPhotoCandidate>();
        var hiddenLicence = 0;
        var hiddenNotPhoto = 0;
        foreach (var page in pages.EnumerateArray())
        {
            if (!TryGetString(page, "title", out var title)
                || !page.TryGetProperty("imageinfo", out var imageInfo)
                || imageInfo.ValueKind != JsonValueKind.Array
                || imageInfo.GetArrayLength() == 0)
            {
                hiddenNotPhoto++;
                continue;
            }

            var info = imageInfo[0];
            var fileName = WikipediaImporter.FileKey(title);
            var mime = GetString(info, "mime");
            var width = GetInt(info, "width");
            var height = GetInt(info, "height");
            var originalUrl = OriginalFileUrl(GetString(info, "url"));
            var thumbnailUrl = CleanThumbnailUrl(GetString(info, "thumburl"));
            var descriptionUrl = GetString(info, "descriptionurl");
            var metadata = info.TryGetProperty("extmetadata", out var metadataElement)
                ? metadataElement
                : default;
            var objectName = WikipediaImporter.MetaValue(metadata, "ObjectName");
            var description = WikipediaImporter.MetaValue(metadata, "ImageDescription");
            var categories = WikipediaImporter.MetaValue(metadata, "Categories");
            var date = WikipediaImporter.MetaValue(metadata, "DateTimeOriginal");
            var artist = WikipediaImporter.MetaValue(metadata, "Artist");
            var licenseName = WikipediaImporter.MetaValue(metadata, "LicenseShortName");
            var licenseUrl = WikipediaImporter.MetaValue(metadata, "LicenseUrl");
            var photoInfo = new WikipediaImporter.ImageInfo(fileName, mime, width, height, originalUrl, thumbnailUrl,
                objectName, description, categories, artist, date, descriptionUrl, licenseName, licenseUrl);
            if (!(mime?.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase) == true
                  || mime?.Equals("image/png", StringComparison.OrdinalIgnoreCase) == true
                  || mime?.Equals("image/webp", StringComparison.OrdinalIgnoreCase) == true)
                || !WikipediaImporter.IsPhoto(photoInfo)
                || HasNameHint(fileName, categories)
                || originalUrl is null)
            {
                hiddenNotPhoto++;
                continue;
            }

            var credit = ImageCreditLookup.CreateCommonsCredit(originalUrl, artist, descriptionUrl, licenseName,
                licenseUrl, width, height);
            var classified = ImageCreditLookup.TryClassify(credit, out _);
            if (classified is null)
            {
                hiddenLicence++;
                continue;
            }

            var attribution = CleanPlainText(
                ImageCreditLookup.CleanAttribution(classified.Attribution, classified.LicenseName), 500);
            candidates.Add(new CommonsPhotoCandidate(fileName,
                CleanPlainText(objectName, 500) ?? CleanPlainText(description, 500) ?? fileName,
                originalUrl,
                thumbnailUrl,
                width,
                height,
                attribution,
                CleanPageUrl(descriptionUrl),
                classified.LicenseName!,
                classified.LicenseUrl,
                classified.LicenseId,
                null));
        }

        var nextContinue = (string?)null;
        var nextCategoryContinuation = (string?)null;
        if (document.RootElement.TryGetProperty("continue", out var continuationValues)
            && continuationValues.ValueKind == JsonValueKind.Object)
        {
            nextContinue = GetString(continuationValues, "continue");
            nextCategoryContinuation = GetString(continuationValues, "gcmcontinue");
        }

        var result = new CandidatePage(candidates, hiddenLicence, hiddenNotPhoto, nextContinue,
            nextCategoryContinuation);
        SetCached(cacheKey, result, CandidatePageTtl);
        return result;
    }

    private T? GetCached<T>(string key) where T : class
    {
        if (!_cache.TryGetValue(key, out TimedCacheValue<T>? cached) || cached is null)
        {
            return null;
        }

        if (cached.ExpiresAt > _timeProvider.GetUtcNow())
        {
            return cached.Value;
        }

        _cache.Remove(key);
        return null;
    }

    private void SetCached<T>(string key, T value, TimeSpan ttl) where T : class
    {
        _cache.Set(key, new TimedCacheValue<T>(value, _timeProvider.GetUtcNow() + ttl), ttl);
    }

    private async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw UpstreamFailure();
        }
        catch (HttpRequestException)
        {
            throw UpstreamFailure();
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode || (int)response.StatusCode is >= 300 and < 400)
            {
                throw UpstreamFailure();
            }

            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || document.RootElement.TryGetProperty("error", out _))
                {
                    document.Dispose();
                    throw UpstreamFailure();
                }

                return document;
            }
            catch (JsonException)
            {
                throw UpstreamFailure();
            }
            catch (IOException)
            {
                throw UpstreamFailure();
            }
            catch (HttpRequestException)
            {
                throw UpstreamFailure();
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw UpstreamFailure();
            }
        }
    }

    private static bool TryNormalizeScientificName(string? value, out string normalized)
    {
        normalized = value is null ? string.Empty : Regex.Replace(value.Trim(), @"\s+", " ");
        return normalized.Length is >= 3 and <= 120 && ScientificNamePattern.IsMatch(normalized);
    }

    private static bool TryReadCursor(string cursor, string scientificName, out CursorState? state)
    {
        state = null;
        if (cursor.Length is 0 or > 600 || !Regex.IsMatch(cursor, @"^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant))
        {
            return false;
        }

        var parts = cursor.Split('.');
        if (parts.Length != 2 || !TryDecodeBase64Url(parts[0], out var payload)
                              || !TryDecodeBase64Url(parts[1], out var signature))
        {
            return false;
        }

        var expectedSignature = HMACSHA256.HashData(CursorSigningKey, payload);
        if (!CryptographicOperations.FixedTimeEquals(expectedSignature, signature))
        {
            return false;
        }

        try
        {
            using var compressed = new MemoryStream(payload);
            using var decompressor = new DeflateStream(compressed, CompressionMode.Decompress);
            using var content = new MemoryStream();
            decompressor.CopyTo(content);
            var parsed = JsonSerializer.Deserialize<CursorState>(content.ToArray(), CursorJsonOptions);
            if (parsed is null || parsed.NameHash != Hash(scientificName.ToLowerInvariant())
                               || parsed.Continue?.Length > 400 || parsed.GcmContinue?.Length > 400)
            {
                return false;
            }

            state = parsed;
            return true;
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException or IOException)
        {
            return false;
        }
    }

    private static string CreateCursor(string scientificName, string category, string? continuation,
        string? categoryContinuation)
    {
        var state = new CursorState
        {
            NameHash = Hash(scientificName.ToLowerInvariant()),
            CategoryHash = Hash(category.ToLowerInvariant()),
            Continue = continuation,
            GcmContinue = categoryContinuation
        };
        var json = JsonSerializer.SerializeToUtf8Bytes(state, CursorJsonOptions);
        using var output = new MemoryStream();
        using (var compressor = new DeflateStream(output, CompressionLevel.Optimal, true))
        {
            compressor.Write(json);
        }

        var payload = output.ToArray();
        var signature = HMACSHA256.HashData(CursorSigningKey, payload);
        return Base64Url(payload) + "." + Base64Url(signature);
    }

    private static bool TryDecodeBase64Url(string value, out byte[] bytes)
    {
        bytes = [];
        var normalized = value.Replace('-', '+').Replace('_', '/');
        normalized += (normalized.Length % 4) switch
        {
            2 => "==",
            3 => "=",
            _ => string.Empty
        };
        try
        {
            bytes = Convert.FromBase64String(normalized);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string Base64Url(byte[] value)
    {
        return Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-')
            .Replace('/', '_');
    }

    private static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    private static CommonsPhotoCandidatesResponse NotFoundResponse()
    {
        return new CommonsPhotoCandidatesResponse(null, null, false, null, 0, 0, [], null,
            new CommonsCandidatesHidden(0, 0));
    }

    private static bool HasNameHint(string fileName, string? categories)
    {
        return NameHintPattern.IsMatch(fileName.Replace('_', ' '))
               || categories is not null && NameHintPattern.IsMatch(categories.Replace('_', ' '));
    }

    private static string? OriginalFileUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("upload.wikimedia.org", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return new UriBuilder(uri) { Query = string.Empty, Fragment = string.Empty }.Uri.ToString();
    }

    private static string? CleanThumbnailUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !(uri.Host.Equals("upload.wikimedia.org", StringComparison.OrdinalIgnoreCase)
                 || uri.Host.Equals("thumb.wikimedia.org", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(item => !Uri.UnescapeDataString(item.Split('=', 2)[0])
                .StartsWith("utm_", StringComparison.OrdinalIgnoreCase));
        return new UriBuilder(uri) { Query = string.Join('&', query), Fragment = string.Empty }.Uri.ToString();
    }

    private static string? CleanPageUrl(string? value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
               && uri.Scheme == Uri.UriSchemeHttps
               && uri.Host.Equals("commons.wikimedia.org", StringComparison.OrdinalIgnoreCase)
            ? new UriBuilder(uri) { Query = string.Empty, Fragment = string.Empty }.Uri.ToString()
            : null;
    }

    private static string? CleanPlainText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var clean = Regex.Replace(value, @"\s+", " ").Trim();
        return clean.Length == 0 ? null : clean[..Math.Min(clean.Length, maxLength)];
    }

    private static string NormalizeCategory(string category)
    {
        var normalized = category.Trim();
        if (normalized.StartsWith("Category:", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["Category:".Length..];
        }

        return Regex.Replace(normalized.Replace('_', ' '), @"\s+", " ").Trim();
    }

    private static string CategoryUrl(string category)
    {
        return "https://commons.wikimedia.org/wiki/Category:" + Uri.EscapeDataString(category.Replace(' ', '_'));
    }

    private static Uri CommonsApiUri(string query)
    {
        return new Uri("https://commons.wikimedia.org/w/api.php?" + query);
    }

    private static string BuildQuery(params (string Key, string Value)[] parameters)
    {
        return string.Join("&",
            parameters.Select(parameter => Uri.EscapeDataString(parameter.Key) + "="
                                                                               + Uri.EscapeDataString(
                                                                                   parameter.Value)));
    }

    private static bool TryGetString(JsonElement element, string property, out string value)
    {
        value = string.Empty;
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var token)
                                                      || token.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = token.GetString() ?? string.Empty;
        return value.Length > 0;
    }

    private static string? GetString(JsonElement element, string property)
    {
        return TryGetString(element, property, out var value) ? value : null;
    }

    private static string? BindingValue(JsonElement binding, string name)
    {
        return binding.ValueKind == JsonValueKind.Object && binding.TryGetProperty(name, out var value)
            ? GetString(value, "value")
            : null;
    }

    private static int GetInt(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(property, out var value)
               && value.ValueKind == JsonValueKind.Number
               && value.TryGetInt32(out var number)
            ? number
            : 0;
    }

    private static ImageCreditLookupException UpstreamFailure()
    {
        return new ImageCreditLookupException(StatusCodes.Status502BadGateway, UpstreamUnavailableMessage);
    }

    private sealed record CategoryResolution(
        bool Found,
        string? Category,
        string? Source,
        int SubcategoryCount,
        int TotalFiles);

    private sealed record WikidataCategory(string Item, bool IsSpecies, string Category);

    private sealed record CandidatePage(
        IReadOnlyList<CommonsPhotoCandidate> Candidates,
        int HiddenLicence,
        int HiddenNotPhoto,
        string? Continue,
        string? GcmContinue);

    private sealed record TimedCacheValue<T>(T Value, DateTimeOffset ExpiresAt) where T : class;

    private sealed class CursorState
    {
        [JsonPropertyName("n")] public string NameHash { get; set; } = string.Empty;

        [JsonPropertyName("h")] public string CategoryHash { get; set; } = string.Empty;

        [JsonPropertyName("c")] public string? Continue { get; set; }

        [JsonPropertyName("g")] public string? GcmContinue { get; set; }
    }
}