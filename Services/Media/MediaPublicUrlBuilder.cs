namespace AnimalDatabase.Api.Services.Media;

public static class MediaPublicUrlBuilder
{
    public static string Build(string publicBaseUrl, string objectKey)
    {
        var key = objectKey.TrimStart('/');
        if (Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var absolute) &&
            (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps))
        {
            return new Uri(absolute.ToString().TrimEnd('/') + "/" + key).ToString();
        }

        var prefix = "/" + publicBaseUrl.Trim().Trim('/');
        return prefix + "/" + key;
    }
}