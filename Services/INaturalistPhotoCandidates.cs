using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;

namespace AnimalDatabase.Api.Services;

public sealed class INaturalistPhotoCandidates : IPhotoCandidateProvider
{
    public const string UpstreamUnavailableMessage = "iNaturalist is busy right now. Try again in a minute.";
    public const string InvalidCursorMessage = "That page of photos is no longer valid. Search again.";
    private const int PageSize = 20;
    private static readonly string[] AllowedPhotoLicenses = ["cc0", "cc-by", "cc-by-sa", "cc-by-nc", "cc-by-nc-sa"];
    private static readonly Regex ScientificNamePattern = new(@"^[\p{L} .×-]+$", RegexOptions.CultureInvariant);
    private readonly INaturalistApiClient _client;
    private readonly IAnimalRepository _repository;

    public INaturalistPhotoCandidates(INaturalistApiClient client, IAnimalRepository repository)
    {
        _client = client;
        _repository = repository;
    }

    public string Source => "inaturalist";

    public async Task<CommonsPhotoCandidatesResponse> GetAsync(string scientificName, string? cursor, int? animalId,
        Role? viewer, CancellationToken cancellationToken = default)
    {
        if (!TryNormalizeScientificName(scientificName, out var normalizedName))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, "Enter a scientific name first.");
        }

        var pageNumber = 1;
        if (cursor is not null && (!int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture,
                out pageNumber) || pageNumber is < 2 or > 500))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, InvalidCursorMessage);
        }

        using var document = await GetObservationsAsync(normalizedName, pageNumber, cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Array)
        {
            throw UpstreamFailure();
        }

        var candidates = new List<CommonsPhotoCandidate>();
        var seenPhotoIds = new HashSet<string>(StringComparer.Ordinal);
        var hiddenLicence = 0;
        var hiddenNotPhoto = 0;
        foreach (var observation in results.EnumerateArray())
        {
            if (!string.Equals(GetString(observation, "quality_grade"), "research", StringComparison.OrdinalIgnoreCase)
                || !observation.TryGetProperty("photos", out var photos)
                || photos.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var observationId = GetId(observation, "id");
            if (observationId is null)
            {
                continue;
            }

            foreach (var photo in photos.EnumerateArray())
            {
                if (photo.ValueKind != JsonValueKind.Object)
                {
                    hiddenNotPhoto++;
                    continue;
                }

                var licenseCode = GetString(photo, "license_code");
                if (!INaturalistPhotoMetadata.TryClassifyLicenseCode(licenseCode, out var license))
                {
                    hiddenLicence++;
                    continue;
                }

                var photoId = GetId(photo, "id");
                var squareUrl = GetString(photo, "url");
                if (photoId is null
                    || !INaturalistPhotoMetadata.TryGetPhotoId(squareUrl, out var urlPhotoId)
                    || !photoId.Equals(urlPhotoId, StringComparison.Ordinal))
                {
                    hiddenNotPhoto++;
                    continue;
                }

                if (!seenPhotoIds.Add(photoId))
                {
                    continue;
                }

                var largeUrl = INaturalistPhotoMetadata.ToSizedPhotoUrl(squareUrl, "large");
                var thumbnailUrl = INaturalistPhotoMetadata.ToSizedPhotoUrl(squareUrl, "medium");
                if (largeUrl is null || thumbnailUrl is null)
                {
                    hiddenNotPhoto++;
                    continue;
                }

                var attribution = INaturalistPhotoMetadata.PhotographerAttribution(
                    GetString(photo, "attribution"));
                if (attribution is null && observation.TryGetProperty("user", out var user)
                                        && user.ValueKind == JsonValueKind.Object)
                {
                    attribution = GetString(user, "name") ?? GetString(user, "login");
                }

                var width = GetInt(photo, "original_dimensions", "width");
                var height = GetInt(photo, "original_dimensions", "height");
                var licenseId = LicenseCatalog.Pickable.FirstOrDefault(entry =>
                    string.Equals(entry.Name, license.Name, StringComparison.OrdinalIgnoreCase))?.Id;
                candidates.Add(new CommonsPhotoCandidate(
                    $"Photo-{photoId}.jpg",
                    ObservationTitle(observation, observationId),
                    largeUrl,
                    thumbnailUrl,
                    width,
                    height,
                    attribution,
                    INaturalistPhotoMetadata.ObservationPageUrl(observationId),
                    license.Name!,
                    license.Url,
                    licenseId,
                    null));
            }
        }

        var keys = candidates.SelectMany(candidate => AnimalImageIdentity.Keys(candidate.Url))
            .ToHashSet(StringComparer.Ordinal);
        var usages = keys.Count == 0
            ? new Dictionary<string, UsedOnAnimal>()
            : await _repository.FindUsedImagesAsync(keys, viewer, animalId, cancellationToken);
        var markedCandidates = candidates.Select(candidate => candidate with
        {
            UsedOnAnimal = AnimalImageIdentity.Keys(candidate.Url)
                .Select(key => usages.GetValueOrDefault(key))
                .FirstOrDefault(usage => usage is not null)
        }).ToArray();

        var totalObservations = GetInt(document.RootElement, "total_results");
        var nextCursor = pageNumber * PageSize < totalObservations
            ? (pageNumber + 1).ToString(CultureInfo.InvariantCulture)
            : null;
        return new CommonsPhotoCandidatesResponse(null, null, true, Source, 0, totalObservations,
            markedCandidates, nextCursor, new CommonsCandidatesHidden(hiddenLicence, hiddenNotPhoto))
        {
            Source = Source
        };
    }

    private async Task<JsonDocument> GetObservationsAsync(string scientificName, int page,
        CancellationToken cancellationToken)
    {
        var parameters = new (string Key, string Value)[]
        {
            ("taxon_name", scientificName),
            ("quality_grade", "research"),
            ("photos", "true"),
            ("photo_license", string.Join(',', AllowedPhotoLicenses)),
            ("per_page", PageSize.ToString(CultureInfo.InvariantCulture)),
            ("page", page.ToString(CultureInfo.InvariantCulture))
        };
        var query = string.Join("&", parameters.Select(parameter =>
            Uri.EscapeDataString(parameter.Key) + "=" + Uri.EscapeDataString(parameter.Value)));
        var response = await _client.GetAsync(new Uri("https://api.inaturalist.org/v1/observations?" + query),
            cancellationToken);
        try
        {
            return JsonDocument.Parse(response);
        }
        catch (JsonException)
        {
            throw UpstreamFailure();
        }
    }

    private static bool TryNormalizeScientificName(string? value, out string normalized)
    {
        normalized = value?.Trim() ?? string.Empty;
        return normalized.Length >= 3 && ScientificNamePattern.IsMatch(normalized);
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(property, out var value)
               && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static string ObservationTitle(JsonElement observation, string observationId)
    {
        var titleParts = new List<string>(2);
        if (DateOnly.TryParseExact(GetString(observation, "observed_on"), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var observedOn))
        {
            titleParts.Add(observedOn.ToString("d MMM yyyy", CultureInfo.InvariantCulture));
        }

        var placeGuess = GetString(observation, "place_guess");
        if (!string.IsNullOrWhiteSpace(placeGuess))
        {
            titleParts.Add(Regex.Replace(placeGuess, @"\s+", " ").Trim());
        }

        return titleParts.Count == 0
            ? $"iNaturalist observation {observationId}"
            : string.Join(" · ", titleParts);
    }

    private static string? GetId(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.String => value.GetString(),
            _ => null
        };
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

    private static int GetInt(JsonElement element, string parentProperty, string property)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(parentProperty, out var parent)
            ? GetInt(parent, property)
            : 0;
    }

    private static ImageCreditLookupException UpstreamFailure()
    {
        return new ImageCreditLookupException(StatusCodes.Status502BadGateway, UpstreamUnavailableMessage);
    }
}