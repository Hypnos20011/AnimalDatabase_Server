namespace AnimalDatabase.Api.Services;

public static class AnimalImageIdentity
{
    public static IReadOnlySet<string> Keys(string url, string? openverseId = null)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var id = openverseId;
        if (string.IsNullOrWhiteSpace(id) && ImageCreditLookup.TryGetOpenverseId(url, out var parsedId))
        {
            id = parsedId;
        }

        if (!string.IsNullOrWhiteSpace(id))
        {
            keys.Add("openverse:" + id.Trim().ToLowerInvariant());
        }

        if (INaturalistPhotoMetadata.TryGetPhotoId(url, out var inaturalistPhotoId))
        {
            keys.Add("inaturalist:" + inaturalistPhotoId);
        }

        if (ImageCreditLookup.TryGetWikimediaFileSource(url, out var source))
        {
            var fileName = WikipediaImporter.FileNameFromUrl(source.FileUri.AbsolutePath);
            if (fileName is not null)
            {
                var fileKey = WikipediaImporter.FileKey(fileName);
                var prefix = source.Language is null ? "commons:" : $"wikipedia-{source.Language.ToLowerInvariant()}:";
                keys.Add(prefix + fileKey);
            }
        }

        if (keys.Count == 0)
        {
            keys.Add("url:" + Normalize(url));
        }

        return keys;
    }

    public static bool SamePhoto(string leftUrl, string? leftOpenverseId, string rightUrl, string? rightOpenverseId)
    {
        return Keys(leftUrl, leftOpenverseId).Overlaps(Keys(rightUrl, rightOpenverseId));
    }

    public static bool Matches(string? left, string? right)
    {
        return left is not null && right is not null && MatchesImageUrls(left, right);
    }

    public static bool IsNew(string url, IEnumerable<string> existingUrls)
    {
        return IsOpenverseReference(url) || !existingUrls.Any(existingUrl => Matches(url, existingUrl));
    }

    public static string Normalize(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Query))
        {
            return WikimediaUrl.Normalize(url);
        }

        var queryParts = uri.Query[1..].Split('&', StringSplitOptions.RemoveEmptyEntries);
        var retainedParts = queryParts.Where(part =>
        {
            var separator = part.IndexOf('=');
            var key = separator < 0 ? part : part[..separator];
            return !Uri.UnescapeDataString(key).StartsWith("utm_", StringComparison.OrdinalIgnoreCase);
        }).ToArray();
        var queryStart = url.IndexOf('?');
        var fragmentStart = url.IndexOf('#', queryStart);
        var baseUrl = fragmentStart < 0 ? url[..queryStart] : url[..queryStart] + url[fragmentStart..];
        var cleaned = retainedParts.Length == 0
            ? baseUrl
            : url[..queryStart] + "?" + string.Join("&", retainedParts)
              + (fragmentStart < 0 ? string.Empty : url[fragmentStart..]);
        return WikimediaUrl.Normalize(cleaned);
    }

    private static bool IsOpenverseReference(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
               && (uri.Host.Equals("openverse.org", StringComparison.OrdinalIgnoreCase)
                   || uri.Host.EndsWith(".openverse.org", StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchesImageUrls(string left, string right)
    {
        var leftIsINaturalist = INaturalistPhotoMetadata.TryGetPhotoId(left, out var leftPhotoId);
        var rightIsINaturalist = INaturalistPhotoMetadata.TryGetPhotoId(right, out var rightPhotoId);
        if (leftIsINaturalist || rightIsINaturalist)
        {
            return leftIsINaturalist && rightIsINaturalist
                                     && leftPhotoId.Equals(rightPhotoId, StringComparison.Ordinal);
        }

        return Normalize(left).Equals(Normalize(right), StringComparison.Ordinal);
    }
}