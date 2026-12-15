using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Services;

public interface IImageCreditLookup
{
    Task<ImageCredit> LookupAsync(string input, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AnimalImage>> PrepareForSaveAsync(IReadOnlyList<CreateAnimalImageRequest> images,
        IReadOnlyList<AnimalImage>? storedImages = null, CancellationToken cancellationToken = default);

    Task<ImageCredit?> LookupWikimediaAsync(string fileUrl, bool allowNoDerivatives,
        CancellationToken cancellationToken = default);
}

public sealed class ImageCreditLookupException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

internal sealed record WikimediaFileSource(Uri FileUri, string? Language);

public sealed partial class ImageCreditLookup : IImageCreditLookup
{
    public const string NoDerivativesMessage =
        "This image does not allow changes (ND licence). The site crops photos and adds text, so it cannot be used.";

    public const string UnsupportedSourceMessage =
        "Only Wikimedia Commons, Wikipedia, Openverse or iNaturalist photo picker images can be added. For other sites, find the image on openverse.org and paste that link.";

    public const string LicenseCheckUnavailableMessage =
        "Couldn't check the photo licence right now. Try again in a minute.";

    private static readonly string[] OpenverseSlugs = ["by", "by-sa", "by-nc", "by-nc-sa", "cc0", "pdm"];
    private readonly HashSet<string> _allowedHosts;
    private readonly HttpClient _client;
    private readonly INaturalistApiClient? _inaturalist;

    public ImageCreditLookup(HttpClient client, MediaSettings settings, INaturalistApiClient? inaturalist = null)
    {
        _client = client;
        _allowedHosts = new HashSet<string>(settings.AllowedHosts ?? [], StringComparer.OrdinalIgnoreCase);
        _inaturalist = inaturalist;
    }

    public async Task<ImageCredit> LookupAsync(string input, CancellationToken cancellationToken = default)
    {
        return await VerifyImageAsync(input, cancellationToken);
    }

    public async Task<IReadOnlyList<AnimalImage>> PrepareForSaveAsync(IReadOnlyList<CreateAnimalImageRequest> images,
        IReadOnlyList<AnimalImage>? storedImages = null, CancellationToken cancellationToken = default)
    {
        storedImages ??= [];
        var preparedImages = new List<AnimalImage>(images.Count);
        for (var index = 0; index < images.Count; index++)
        {
            var image = images[index];
            var normalizedUrl = AnimalImageIdentity.Normalize(image.Url);
            var storedImage = storedImages.FirstOrDefault(existing =>
                AnimalImageIdentity.Matches(normalizedUrl, existing.Url));
            if (storedImage is not null)
            {
                var (licenseName, licenseUrl) = ResolveExistingLicense(image.LicenseName, storedImage);
                image.Url = normalizedUrl;
                image.LicenseName = licenseName;
                image.LicenseUrl = licenseUrl;
                image.SourcePageUrl = NormalizeHttpUrl(image.SourcePageUrl, 500);
                preparedImages.Add(CreateAnimalImage(image, normalizedUrl, image.Attribution, image.SourcePageUrl,
                    licenseName, licenseUrl, storedImage.OpenverseId, storedImage.Id));
                continue;
            }

            ImageCredit credit;
            try
            {
                credit = INaturalistPhotoMetadata.TryGetPhotoId(image.Url, out var photoId)
                    ? await LookupINaturalistPhotoAsync(image, photoId, cancellationToken)
                    : await VerifyImageAsync(image.Url, cancellationToken);
            }
            catch (ImageCreditLookupException exception)
            {
                throw AddPhotoContext(exception, image, index);
            }

            normalizedUrl = AnimalImageIdentity.Normalize(credit.Url);
            var attribution = FirstNonEmpty(credit.Attribution, NormalizeText(image.Attribution, 500));
            var sourcePageUrl = FirstNonEmpty(credit.SourcePageUrl, NormalizeSourcePageUrl(image.SourcePageUrl));
            image.Url = normalizedUrl;
            image.Attribution = attribution;
            image.SourcePageUrl = sourcePageUrl;
            image.LicenseName = credit.LicenseName;
            image.LicenseUrl = credit.LicenseUrl;
            preparedImages.Add(CreateAnimalImage(image, normalizedUrl, attribution, sourcePageUrl,
                credit.LicenseName, credit.LicenseUrl, credit.OpenverseId, 0));
        }

        return preparedImages;
    }

    public async Task<ImageCredit?> LookupWikimediaAsync(string fileUrl, bool allowNoDerivatives,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetWikimediaFileSource(fileUrl, out var source))
        {
            return null;
        }

        var fileUri = source.FileUri;
        var fileName = WikipediaImporter.FileNameFromUrl(fileUri.AbsolutePath);
        if (fileName is null)
        {
            return null;
        }

        var title = "File:" + WikipediaImporter.FileKey(fileName);
        var query = "action=query&titles=" + Uri.EscapeDataString(title) +
                    "&prop=imageinfo&iiprop=url%7Csize%7Cextmetadata" +
                    "&iiextmetadatafilter=Artist%7CLicenseShortName%7CLicenseUrl" +
                    "&iiextmetadatalanguage=en&format=json&formatversion=2";
        var apiHost = source.Language is null ? "commons.wikimedia.org" : $"{source.Language}.wikipedia.org";
        using var response = await SendAsync(new Uri($"https://{apiHost}/w/api.php?" + query), cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            throw CreateHttpException(response.StatusCode,
                source.Language is null ? "Wikimedia Commons" : "Wikipedia");
        }

        var serviceName = source.Language is null ? "Wikimedia Commons" : "Wikipedia";
        using var document = await ReadJsonAsync(response, serviceName, cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("query", out var queryElement)
            || queryElement.ValueKind != JsonValueKind.Object
            || !queryElement.TryGetProperty("pages", out var pages)
            || pages.ValueKind != JsonValueKind.Array)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                $"{serviceName} returned invalid image credit data.");
        }

        if (pages.GetArrayLength() == 0)
        {
            return null;
        }

        var page = pages[0];
        if (page.ValueKind != JsonValueKind.Object)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                $"{serviceName} returned invalid image credit data.");
        }

        if (page.TryGetProperty("missing", out _))
        {
            return null;
        }

        if (!page.TryGetProperty("imageinfo", out var imageInfo) || imageInfo.ValueKind != JsonValueKind.Array)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                $"{serviceName} returned invalid image credit data.");
        }

        if (imageInfo.GetArrayLength() == 0)
        {
            return null;
        }

        var imageInfoEntry = imageInfo[0];
        if (imageInfoEntry.ValueKind != JsonValueKind.Object)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                $"{serviceName} returned invalid image credit data.");
        }

        var metadata = imageInfoEntry.TryGetProperty("extmetadata", out var metadataElement)
            ? metadataElement
            : default;
        var commonsCredit = CreateCommonsCredit(fileUrl,
            WikipediaImporter.MetaValue(metadata, "Artist"),
            GetString(imageInfoEntry, "descriptionurl"),
            WikipediaImporter.MetaValue(metadata, "LicenseShortName"),
            WikipediaImporter.MetaValue(metadata, "LicenseUrl"),
            GetInt(imageInfoEntry, "width"), GetInt(imageInfoEntry, "height"));
        if (!allowNoDerivatives && IsNoDerivatives(commonsCredit.LicenseName))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, NoDerivativesMessage);
        }

        return commonsCredit;
    }

    public static ImageCredit CreateCommonsCredit(string url, string? attribution, string? sourcePageUrl,
        string? licenseName, string? licenseUrl, int? width = null, int? height = null)
    {
        var normalizedLicenseName = NormalizeText(licenseName, 80);
        var normalizedAttribution = NormalizeText(attribution, 500);
        if (normalizedAttribution is not null && normalizedLicenseName is not null)
        {
            normalizedAttribution = StripLicenseSuffix(normalizedAttribution, normalizedLicenseName);
        }

        return new ImageCredit
        {
            Url = NormalizeWikimediaUrl(url),
            Attribution = normalizedAttribution,
            SourcePageUrl = NormalizeSourcePageUrl(sourcePageUrl),
            LicenseName = normalizedLicenseName,
            LicenseUrl = NormalizeHttpUrl(licenseUrl, 500),
            Width = width,
            Height = height
        };
    }

    public static bool TryGetOpenverseId(string? input, out string id)
    {
        id = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var candidate = input.Trim();
        if (OpenverseUuid().IsMatch(candidate))
        {
            id = candidate.ToLowerInvariant();
            return true;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !(uri.Host.Equals("openverse.org", StringComparison.OrdinalIgnoreCase)
                 || uri.Host.Equals("www.openverse.org", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var match = OpenversePath().Match(uri.AbsolutePath);
        if (!match.Success)
        {
            return false;
        }

        id = match.Groups["id"].Value.ToLowerInvariant();
        return true;
    }

    public static bool IsOpenverseHost(string input)
    {
        return Uri.TryCreate(input, UriKind.Absolute, out var uri)
               && (uri.Host.Equals("openverse.org", StringComparison.OrdinalIgnoreCase)
                   || uri.Host.Equals("www.openverse.org", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsWikimediaFileUrl(string value)
    {
        return TryGetWikimediaFileSource(value, out _);
    }

    public static string? MapOpenverseLicense(string? slug, string? version)
    {
        if (slug is null || !OpenverseSlugs.Contains(slug, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        var displayName = slug.ToLowerInvariant() switch
        {
            "cc0" => "CC0",
            "pdm" => "Public domain",
            _ => "CC " + slug.ToUpperInvariant() +
                 (string.IsNullOrWhiteSpace(version) ? string.Empty : " " + version.Trim())
        };
        return NormalizeText(displayName, 80);
    }

    public static bool IsNoDerivatives(string? licenseName)
    {
        return licenseName is not null &&
               (licenseName.Contains("ND", StringComparison.OrdinalIgnoreCase)
                || licenseName.Contains("NoDeriv", StringComparison.OrdinalIgnoreCase));
    }

    public static string? CleanAttribution(string? attribution, string? licenseName)
    {
        if (attribution is null)
        {
            return null;
        }

        var clean = attribution;
        if (Regex.IsMatch(clean, "<[^>]+>"))
        {
            clean = WebUtility.HtmlDecode(Regex.Replace(clean, "<[^>]+>", " "));
            clean = Regex.Replace(clean, @"\s+", " ").Trim();
        }

        return licenseName is null ? clean : StripLicenseSuffix(clean, licenseName);
    }

    public static ImageCredit? TryClassify(ImageCredit credit, out string? rejectionMessage)
    {
        var classification = LicenseCatalog.Classify(credit.LicenseName, credit.LicenseUrl);
        if (!classification.Allowed)
        {
            rejectionMessage = CreateUnsupportedLicenseException(credit.LicenseName, classification.Reason).Message;
            return null;
        }

        rejectionMessage = null;
        return new ImageCredit
        {
            Url = credit.Url,
            Attribution = credit.Attribution,
            SourcePageUrl = credit.SourcePageUrl,
            LicenseName = classification.Name,
            LicenseUrl = classification.Url,
            LicenseId = LicenseCatalog.Pickable.FirstOrDefault(entry =>
                string.Equals(entry.Name, classification.Name, StringComparison.OrdinalIgnoreCase))?.Id,
            OpenverseId = credit.OpenverseId,
            Width = credit.Width,
            Height = credit.Height,
            UsedOnAnimal = credit.UsedOnAnimal
        };
    }

    private async Task<ImageCredit> LookupOpenverseAsync(string id, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            OpenverseUri($"v1/images/{id}/"), cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new ImageCreditLookupException(StatusCodes.Status404NotFound, "Couldn't find that Openverse image.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw CreateHttpException(response.StatusCode, "Openverse");
        }

        using var document = await ReadJsonAsync(response, "Openverse", cancellationToken);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                "Openverse returned invalid image credit data.");
        }

        var slug = GetString(root, "license");
        if (string.Equals(slug, "by-nd", StringComparison.OrdinalIgnoreCase)
            || string.Equals(slug, "by-nc-nd", StringComparison.OrdinalIgnoreCase))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, NoDerivativesMessage);
        }

        var licenseName = MapOpenverseLicense(slug, GetString(root, "license_version"));
        if (licenseName is null)
        {
            if (string.IsNullOrWhiteSpace(slug))
            {
                throw CreateUnsupportedLicenseException(null);
            }

            throw CreateUnsupportedLicenseException(slug);
        }

        var classification = LicenseCatalog.Classify(licenseName);
        if (!classification.Allowed)
        {
            throw CreateUnsupportedLicenseException(licenseName, classification.Reason);
        }

        var directUrl = NormalizeHttpUrl(GetString(root, "url"), 500);
        if (directUrl is null || !Uri.TryCreate(directUrl, UriKind.Absolute, out var fileUri))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest,
                "The Openverse image did not include a valid https image link.");
        }

        ValidateAllowedOpenverseHost(fileUri);
        var url = fileUri.Host.Equals("upload.wikimedia.org", StringComparison.OrdinalIgnoreCase)
                  || fileUri.Host.Equals("thumb.wikimedia.org", StringComparison.OrdinalIgnoreCase)
            ? NormalizeWikimediaUrl(StripTrackingParameters(directUrl))
            : directUrl;
        var fallback = new ImageCredit
        {
            Url = url,
            Attribution = NormalizeText(GetString(root, "creator"), 500),
            SourcePageUrl = NormalizeHttpUrl(GetString(root, "foreign_landing_url"), 500),
            LicenseName = classification.Name,
            LicenseUrl = classification.Url,
            OpenverseId = id,
            Width = GetInt(root, "width"),
            Height = GetInt(root, "height")
        };

        if (!TryGetWikimediaFileSource(url, out _))
        {
            return fallback;
        }

        try
        {
            var commonsCredit = await LookupWikimediaAsync(url, true, cancellationToken);
            return commonsCredit is null ? fallback : MergeMissing(commonsCredit, fallback);
        }
        catch (ImageCreditLookupException exception) when (exception.StatusCode == StatusCodes.Status404NotFound)
        {
            return fallback;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(Uri uri, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        try
        {
            response = await _client.SendAsync(request,
                HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                "The image credit service took too long to answer.");
        }
        catch (HttpRequestException)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                "The image credit service could not be reached.");
        }

        if ((int)response.StatusCode is >= 300 and < 400)
        {
            response.Dispose();
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                "The image credit service returned an unsupported redirect.");
        }

        return response;
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, string serviceName,
        CancellationToken cancellationToken)
    {
        try
        {
            return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken);
        }
        catch (JsonException)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                $"{serviceName} returned invalid image credit data.");
        }
    }

    private Uri OpenverseUri(string path)
    {
        return new Uri(_client.BaseAddress ?? new Uri("https://api.openverse.org/"), path);
    }

    private void ValidateAllowedOpenverseHost(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo)
            || IPAddress.TryParse(uri.Host, out _) || !_allowedHosts.Contains(uri.Host))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest,
                $"The image host '{uri.Host}' is not allowed for self-hosting. It can be added to Media:AllowedHosts.");
        }
    }

    private static ImageCredit MergeMissing(ImageCredit source, ImageCredit fallback)
    {
        return new ImageCredit
        {
            Url = source.Url,
            Attribution = FirstNonEmpty(source.Attribution, fallback.Attribution),
            SourcePageUrl = FirstNonEmpty(source.SourcePageUrl, fallback.SourcePageUrl),
            LicenseName = FirstNonEmpty(source.LicenseName, fallback.LicenseName),
            LicenseUrl = FirstNonEmpty(source.LicenseUrl, fallback.LicenseUrl),
            OpenverseId = fallback.OpenverseId,
            Width = source.Width ?? fallback.Width,
            Height = source.Height ?? fallback.Height
        };
    }

    private static string? FirstNonEmpty(string? primary, string? fallback)
    {
        return string.IsNullOrWhiteSpace(primary) ? fallback : primary;
    }

    private static ImageCreditLookupException AddPhotoContext(ImageCreditLookupException exception,
        CreateAnimalImageRequest image, int index)
    {
        var identifiers = new List<string>();
        if (INaturalistPhotoMetadata.TryGetObservationId(image.SourcePageUrl, out var observationId))
        {
            identifiers.Add($"iNaturalist observation {observationId}");
        }

        if (INaturalistPhotoMetadata.TryGetPhotoId(image.Url, out var photoId))
        {
            identifiers.Add($"photo {photoId}");
        }

        var attribution = NormalizeText(image.Attribution, 100);
        if (attribution is not null)
        {
            identifiers.Add($"by {attribution}");
        }
        else if (identifiers.Count == 0 && Uri.TryCreate(image.Url, UriKind.Absolute, out var photoUri))
        {
            var fileName = Path.GetFileName(photoUri.AbsolutePath);
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                identifiers.Add(Uri.UnescapeDataString(fileName));
            }
        }

        var identity = identifiers.Count == 0 ? string.Empty : $" ({string.Join(", ", identifiers)})";
        return new ImageCreditLookupException(exception.StatusCode,
            $"Photo {index + 1}{identity}: {exception.Message}");
    }

    private async Task<ImageCredit> VerifyImageAsync(string input, CancellationToken cancellationToken)
    {
        try
        {
            ImageCredit credit;
            if (TryGetOpenverseId(input, out var id))
            {
                credit = await LookupOpenverseAsync(id, cancellationToken);
            }
            else if (TryGetWikimediaFileSource(input, out _))
            {
                credit = await LookupWikimediaAsync(input, true, cancellationToken)
                         ?? throw new ImageCreditLookupException(StatusCodes.Status404NotFound,
                             "Couldn't find licence information for that image.");
            }
            else
            {
                throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, UnsupportedSourceMessage);
            }

            var classified = TryClassify(credit, out var rejectionMessage);
            if (classified is null)
            {
                throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, rejectionMessage!);
            }

            return classified;
        }
        catch (ImageCreditLookupException exception) when (exception.StatusCode == StatusCodes.Status502BadGateway)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway, LicenseCheckUnavailableMessage);
        }
    }

    private static ImageCreditLookupException CreateUnsupportedLicenseException(string? licenseName,
        LicenseRejectionReason? reason = null)
    {
        if (reason == LicenseRejectionReason.NoDerivatives)
        {
            return new ImageCreditLookupException(StatusCodes.Status400BadRequest, NoDerivativesMessage);
        }

        var name = string.IsNullOrWhiteSpace(licenseName) ? "unknown" : licenseName;
        return new ImageCreditLookupException(StatusCodes.Status400BadRequest,
            $"This photo's licence ({name}) can't be used. Allowed are CC0, Public domain, CC BY, CC BY-SA, CC BY-NC or CC BY-NC-SA.");
    }

    private async Task<ImageCredit> LookupINaturalistPhotoAsync(CreateAnimalImageRequest image, string photoId,
        CancellationToken cancellationToken)
    {
        if (_inaturalist is null
            || !INaturalistPhotoMetadata.TryGetObservationId(image.SourcePageUrl, out var observationId))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest,
                "Choose iNaturalist photos using the photo picker so its licence can be verified.");
        }

        if (!Uri.TryCreate(image.Url, UriKind.Absolute, out var photoUri))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, UnsupportedSourceMessage);
        }

        ValidateAllowedOpenverseHost(photoUri);
        var uri = new Uri($"https://api.inaturalist.org/v1/observations/{observationId}");
        using var document = await ReadINaturalistObservationAsync(uri, cancellationToken);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Array)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway, LicenseCheckUnavailableMessage);
        }

        if (results.GetArrayLength() == 0)
        {
            throw new ImageCreditLookupException(StatusCodes.Status404NotFound,
                $"Couldn't find iNaturalist observation {observationId}.");
        }

        var observation = results[0];
        if (observation.ValueKind != JsonValueKind.Object)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway, LicenseCheckUnavailableMessage);
        }

        if (!string.Equals(GetString(observation, "quality_grade"), "research", StringComparison.OrdinalIgnoreCase))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest,
                "Only research-grade iNaturalist observation photos can be used.");
        }

        if (!observation.TryGetProperty("photos", out var photos) || photos.ValueKind != JsonValueKind.Array)
        {
            throw new ImageCreditLookupException(StatusCodes.Status404NotFound,
                "Couldn't find that iNaturalist photo in its observation.");
        }

        var photo = photos.EnumerateArray().FirstOrDefault(candidate =>
            string.Equals(GetId(candidate, "id"), photoId, StringComparison.Ordinal)
            && INaturalistPhotoMetadata.TryGetPhotoId(GetString(candidate, "url"), out var candidatePhotoId)
            && string.Equals(candidatePhotoId, photoId, StringComparison.Ordinal));
        if (photo.ValueKind != JsonValueKind.Object)
        {
            throw new ImageCreditLookupException(StatusCodes.Status404NotFound,
                "Couldn't find that iNaturalist photo in its observation.");
        }

        var licenseCode = GetString(photo, "license_code");
        if (!INaturalistPhotoMetadata.TryClassifyLicenseCode(licenseCode, out var classification))
        {
            throw CreateUnsupportedLicenseException(licenseCode, classification.Reason);
        }

        var attribution = INaturalistPhotoMetadata.PhotographerAttribution(GetString(photo, "attribution"));
        if (attribution is null && observation.TryGetProperty("user", out var user)
                                && user.ValueKind == JsonValueKind.Object)
        {
            attribution = GetString(user, "name") ?? GetString(user, "login");
        }

        return new ImageCredit
        {
            Url = AnimalImageIdentity.Normalize(image.Url),
            Attribution = attribution,
            SourcePageUrl = INaturalistPhotoMetadata.ObservationPageUrl(observationId),
            LicenseName = classification.Name,
            LicenseUrl = classification.Url,
            LicenseId = LicenseCatalog.Pickable.FirstOrDefault(entry =>
                string.Equals(entry.Name, classification.Name, StringComparison.OrdinalIgnoreCase))?.Id,
            Width = GetInt(photo, "original_dimensions", "width"),
            Height = GetInt(photo, "original_dimensions", "height")
        };
    }

    private async Task<JsonDocument> ReadINaturalistObservationAsync(Uri uri, CancellationToken cancellationToken)
    {
        try
        {
            return JsonDocument.Parse(await _inaturalist!.GetAsync(uri, cancellationToken));
        }
        catch (JsonException)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway, LicenseCheckUnavailableMessage);
        }
    }

    private static AnimalImage CreateAnimalImage(CreateAnimalImageRequest image, string url, string? attribution,
        string? sourcePageUrl, string? licenseName, string? licenseUrl, string? openverseId, int id)
    {
        return new AnimalImage
        {
            Id = id,
            Kind = image.Kind,
            Url = url,
            Caption = image.Caption,
            Attribution = attribution,
            SourcePageUrl = sourcePageUrl,
            LicenseName = licenseName,
            LicenseUrl = licenseUrl,
            OpenverseId = openverseId,
            FocusX = image.FocusX,
            FocusY = image.FocusY
        };
    }

    private static (string? LicenseName, string? LicenseUrl) ResolveExistingLicense(string? requestedName,
        AnimalImage storedImage)
    {
        var catalogEntry = LicenseCatalog.Pickable.FirstOrDefault(entry =>
            string.Equals(entry.Name, requestedName, StringComparison.OrdinalIgnoreCase));
        if (catalogEntry is not null)
        {
            return (catalogEntry.Name, catalogEntry.Url);
        }

        if (string.Equals(requestedName, storedImage.LicenseName, StringComparison.OrdinalIgnoreCase))
        {
            return (storedImage.LicenseName, storedImage.LicenseUrl);
        }

        throw new ImageCreditLookupException(StatusCodes.Status400BadRequest,
            "Photo licence: pick one of the allowed licences.");
    }

    internal static bool TryGetWikimediaFileSource(string value, out WikimediaFileSource source)
    {
        source = null!;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !(uri.Host.Equals("upload.wikimedia.org", StringComparison.OrdinalIgnoreCase)
                 || uri.Host.Equals("thumb.wikimedia.org", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5 || !parts[0].Equals("wikipedia", StringComparison.Ordinal))
        {
            return false;
        }

        string? language = null;
        if (!parts[1].Equals("commons", StringComparison.OrdinalIgnoreCase))
        {
            if (!Regex.IsMatch(parts[1], @"^[a-z]{2,3}(-[a-z]{2,8})?$", RegexOptions.CultureInvariant))
            {
                return false;
            }

            language = parts[1];
        }

        var isThumb = parts.Length > 2 && parts[2].Equals("thumb", StringComparison.Ordinal);
        if (parts.Length != (isThumb ? 7 : 5))
        {
            return false;
        }

        var hashIndex = isThumb ? 3 : 2;
        if (!Regex.IsMatch(parts[hashIndex], "^[0-9a-f]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || !Regex.IsMatch(parts[hashIndex + 1], "^[0-9a-f]{2}$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || string.IsNullOrWhiteSpace(WikipediaImporter.FileNameFromUrl(uri.AbsolutePath)))
        {
            return false;
        }

        source = new WikimediaFileSource(uri, language);
        return true;
    }

    private static string NormalizeWikimediaUrl(string url)
    {
        return WikimediaUrl.Normalize(StripTrackingParameters(url));
    }

    private static string StripTrackingParameters(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Query))
        {
            return url;
        }

        var query = uri.Query[1..].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(item => !Uri.UnescapeDataString(item.Split('=', 2)[0])
                .StartsWith("utm_", StringComparison.OrdinalIgnoreCase));
        var builder = new UriBuilder(uri) { Query = string.Join('&', query) };
        return builder.Uri.ToString();
    }

    private static string? NormalizeSourcePageUrl(string? value)
    {
        var normalized = NormalizeHttpUrl(value, 500);
        if (normalized is null)
        {
            return null;
        }

        return Uri.TryCreate(normalized, UriKind.Absolute, out var uri)
            ? uri.GetLeftPart(UriPartial.Path)
            : null;
    }

    private static string? NormalizeHttpUrl(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim();
        if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp)
        {
            normalized = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri.ToString();
        }

        return normalized.Length <= maxLength
               && Uri.TryCreate(normalized, UriKind.Absolute, out uri)
               && uri.Scheme == Uri.UriSchemeHttps
               && string.IsNullOrEmpty(uri.UserInfo)
            ? normalized
            : null;
    }

    private static string? NormalizeText(string? value, int maxLength)
    {
        if (value is null)
        {
            return null;
        }

        var normalized = Regex.Replace(value, @"\s+", " ").Trim();
        return normalized.Length == 0 ? null : normalized[..Math.Min(normalized.Length, maxLength)];
    }

    private static string StripLicenseSuffix(string attribution, string licenseName)
    {
        foreach (var separator in new[] { " / ", ", " })
        {
            var suffix = separator + licenseName;
            if (attribution.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return attribution[..^suffix.Length].TrimEnd();
            }
        }

        return attribution;
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(property, out var value)
               && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static int? GetInt(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(property, out var value)
               && value.ValueKind == JsonValueKind.Number
               && value.TryGetInt32(out var number)
            ? number
            : null;
    }

    private static int? GetInt(JsonElement element, string parentProperty, string property)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(parentProperty, out var parent)
            ? GetInt(parent, property)
            : null;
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

    private static ImageCreditLookupException CreateHttpException(HttpStatusCode statusCode, string serviceName)
    {
        return statusCode == HttpStatusCode.TooManyRequests
            ? new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                $"{serviceName} is rate limiting image credit requests.")
            : new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                $"{serviceName} could not provide image credit information.");
    }

    [GeneratedRegex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")]
    private static partial Regex OpenverseUuid();

    [GeneratedRegex(
        "^/(?:[a-zA-Z]{2,3}/)?image/(?<id>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})/?$")]
    private static partial Regex OpenversePath();
}