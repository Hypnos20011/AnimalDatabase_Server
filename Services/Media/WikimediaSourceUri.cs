using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Services.Media;

public static partial class WikimediaSourceUri
{
    public static Uri GetOriginal(Uri source)
    {
        if (!source.Host.Equals("upload.wikimedia.org", StringComparison.OrdinalIgnoreCase) &&
            !source.Host.Equals("thumb.wikimedia.org", StringComparison.OrdinalIgnoreCase))
        {
            return source;
        }

        var match = ThumbnailPath().Match(source.AbsolutePath);
        if (!match.Success)
        {
            return source;
        }

        var path = $"/wikipedia/{match.Groups["project"].Value}/{match.Groups["first"].Value}/" +
                   $"{match.Groups["second"].Value}/{match.Groups["file"].Value}";
        return new UriBuilder(Uri.UriSchemeHttps, "upload.wikimedia.org")
        {
            Path = path
        }.Uri;
    }

    [GeneratedRegex(
        "^/wikipedia/(?<project>[^/]+)/thumb/(?<first>[^/]+)/(?<second>[^/]+)/(?<file>[^/]+)/\\d+px-[^/]+$")]
    private static partial Regex ThumbnailPath();
}