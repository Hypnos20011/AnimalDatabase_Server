using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services.Media;

public static class MediaPresentationFactory
{
    public static MediaPresentation? Create(string? contentHash, string? variantWidths, int? width, int? height,
        IMediaStorage storage)
    {
        if (!IsValidHash(contentHash) || variantWidths is null || width is null || height is null)
        {
            return null;
        }

        var widths = variantWidths.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(value => int.TryParse(value, out var parsed) ? parsed : 0)
            .Where(value => value > 0)
            .Distinct()
            .Order()
            .ToArray();
        if (widths.Length == 0 || widths[^1] != width)
        {
            return null;
        }

        var urls = widths.ToDictionary(value => value, value => storage.GetPublicUrl(ObjectKey(contentHash!, value)));
        var sourceWidth = urls.ContainsKey(960) ? 960 : widths[^1];
        return new MediaPresentation
        {
            Src = urls[sourceWidth],
            Srcset = string.Join(", ", widths.Select(value => $"{urls[value]} {value}w")),
            Width = width.Value,
            Height = height.Value
        };
    }

    public static string ObjectKey(string contentHash, int width)
    {
        return IsValidHash(contentHash) && width > 0
            ? $"{contentHash[..2]}/{contentHash}-{width}.webp"
            : throw new ArgumentException("Invalid media object key components.");
    }

    public static bool IsValidHash(string? contentHash)
    {
        return contentHash is { Length: 32 } &&
               contentHash.All(Uri.IsHexDigit);
    }
}