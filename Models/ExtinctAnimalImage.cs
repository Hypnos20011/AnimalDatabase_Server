using System.Text.Json.Serialization;

namespace AnimalDatabase.Api.Models;

public class ExtinctAnimalImage
{
    public int Id { get; set; }
    public int ExtinctAnimalId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string? Caption { get; set; }
    public string? Attribution { get; set; }
    public string? SourcePageUrl { get; set; }
    public string? LicenseName { get; set; }
    public string? LicenseUrl { get; set; }
    public string? OpenverseId { get; set; }
    public int? FocusX { get; set; }
    public int? FocusY { get; set; }
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; }

    public MediaPresentation? Media { get; set; }

    [JsonIgnore] public string? MediaContentHash { get; set; }
    [JsonIgnore] public string? MediaVariantWidths { get; set; }
    [JsonIgnore] public int? MediaWidth { get; set; }
    [JsonIgnore] public int? MediaHeight { get; set; }
}
