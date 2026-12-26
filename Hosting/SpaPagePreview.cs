using System.Text.RegularExpressions;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;

namespace AnimalDatabase.Api.Hosting;

public static partial class SpaPagePreview
{
    public const string SiteTitle = "Unusual Animals";
    public const string SiteDescription =
        "A browsable index of the weirdest and most wonderful animals on Earth, from the axolotl to the blobfish.";
    public const string SiteImagePath = "/og-image.png";
    public const string SiteImageAlt =
        "Unusual Animals: a browsable index of the weirdest and most wonderful animals on Earth";
    public const int SiteImageWidth = 1200;
    public const int SiteImageHeight = 630;

    public static bool TryGetAnimalId(PathString path, out int id)
    {
        id = 0;
        var value = path.Value;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var match = AnimalPath().Match(value);
        return match.Success && int.TryParse(match.Groups["id"].Value, out id);
    }

    public static async Task<string> RenderAsync(HttpContext context, string indexHtml)
    {
        if (!TryGetAnimalId(context.Request.Path, out var id))
        {
            return indexHtml;
        }

        try
        {
            var repository = context.RequestServices.GetRequiredService<IAnimalRepository>();
            var animal = await repository.GetByIdAsync(id, context.GetViewerRole(), context.RequestAborted);
            return animal is null ? indexHtml : Apply(indexHtml, ForAnimal(context, animal));
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return indexHtml;
        }
    }

    public static PagePreview ForAnimal(HttpContext context, Animal animal)
    {
        var origin = $"{context.Request.Scheme}://{context.Request.Host.Value}";
        var name = string.IsNullOrWhiteSpace(animal.CommonName) ? SiteTitle : animal.CommonName.Trim();
        var scientific = animal.ScientificName?.Trim();
        var profile = Collapse(animal.Profile);
        var snippet = profile.Length > 160 ? profile[..157].TrimEnd() + "..." : profile;
        var description = !string.IsNullOrWhiteSpace(snippet)
            ? snippet
            : string.IsNullOrWhiteSpace(scientific)
                ? $"{name} on Unusual Animals."
                : $"{name} ({scientific}) on Unusual Animals.";
        var photo = AbsoluteUrl(origin, animal.Thumbnail?.Src) ?? AbsoluteUrl(origin, animal.ThumbnailUrl);
        var image = photo ?? AbsoluteUrl(origin, SiteImagePath)!;
        return new PagePreview(
            $"{name} · {SiteTitle}",
            description,
            $"{origin}/animals/{animal.Id}",
            image,
            string.IsNullOrWhiteSpace(scientific) ? name : $"{name} ({scientific})",
            photo is null ? SiteImageWidth : null,
            photo is null ? SiteImageHeight : null);
    }

    public static string Apply(string html, PagePreview preview)
    {
        var updated = html;
        updated = ReplaceTitle(updated, preview.Title);
        updated = ReplaceMeta(updated, "name", "description", preview.Description);
        updated = ReplaceMeta(updated, "property", "og:title", preview.Title);
        updated = ReplaceMeta(updated, "property", "og:description", preview.Description);
        updated = ReplaceMeta(updated, "property", "og:url", preview.Url);
        updated = ReplaceMeta(updated, "property", "og:image", preview.Image);
        updated = ReplaceMeta(updated, "property", "og:image:alt", preview.ImageAlt);
        updated = preview.ImageWidth is int width && preview.ImageHeight is int height
            ? ReplaceMeta(
                ReplaceMeta(updated, "property", "og:image:width", width.ToString()),
                "property",
                "og:image:height",
                height.ToString())
            : RemoveMeta(RemoveMeta(updated, "property", "og:image:width"), "property", "og:image:height");
        updated = ReplaceMeta(updated, "name", "twitter:card", "summary_large_image");
        return updated;
    }

    private static string? AbsoluteUrl(string origin, string? pathOrUrl)
    {
        if (string.IsNullOrWhiteSpace(pathOrUrl))
        {
            return null;
        }

        var value = pathOrUrl.Trim();
        if (value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        return origin.TrimEnd('/') + (value.StartsWith('/') ? value : "/" + value);
    }

    private static string Collapse(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : Whitespace().Replace(value, " ").Trim();
    }

    private static string HtmlEncode(string value)
    {
        return value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
    }

    private static string EscapeReplacement(string value)
    {
        return value.Replace("$", "$$", StringComparison.Ordinal);
    }

    private static string ReplaceTitle(string html, string title)
    {
        return TitleTag().Replace(html, EscapeReplacement($"<title>{HtmlEncode(title)}</title>"), 1);
    }

    private static string ReplaceMeta(string html, string attribute, string key, string content)
    {
        var replacement =
            EscapeReplacement($@"<meta {attribute}=""{key}"" content=""{HtmlEncode(content)}"" />");
        return Regex.Replace(html, MetaPattern(attribute, key), replacement, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    }

    private static string RemoveMeta(string html, string attribute, string key)
    {
        return Regex.Replace(html, MetaPattern(attribute, key), string.Empty, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    }

    private static string MetaPattern(string attribute, string key)
    {
        return $@"<meta\s+[^>]*{attribute}=""{Regex.Escape(key)}""[^>]*>";
    }

    [GeneratedRegex(@"^/animals/(?<id>\d+)/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AnimalPath();

    [GeneratedRegex(@"<title>.*?</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

public sealed record PagePreview(
    string Title,
    string Description,
    string Url,
    string Image,
    string ImageAlt,
    int? ImageWidth = null,
    int? ImageHeight = null);
