namespace AnimalDatabase.Api.Services;

public static class AnimalImageIdentity
{
    public static bool Matches(string? left, string? right) =>
        left is not null && right is not null
        && Normalize(left).Equals(Normalize(right), StringComparison.Ordinal);

    public static bool IsNew(string url, IEnumerable<string> existingUrls) =>
        IsOpenverseReference(url) || !existingUrls.Any(existingUrl => Matches(url, existingUrl));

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

    private static bool IsOpenverseReference(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Host.Equals("openverse.org", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".openverse.org", StringComparison.OrdinalIgnoreCase));
}