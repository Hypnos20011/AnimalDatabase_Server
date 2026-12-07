using System.Text.Json.Serialization;

namespace AnimalDatabase.Api.Models;

public class TopSearch
{
    public int AnimalId { get; set; }
    public string CommonName { get; set; } = string.Empty;
    public string? ThumbnailUrl { get; set; }
    public MediaPresentation? Thumbnail { get; set; }
    public int SearchCount { get; set; }

    [JsonIgnore] public string? ThumbnailContentHash { get; set; }
    [JsonIgnore] public string? ThumbnailVariantWidths { get; set; }
    [JsonIgnore] public int? ThumbnailWidth { get; set; }
    [JsonIgnore] public int? ThumbnailHeight { get; set; }
}