using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnimalDatabase.Api.Models;

public class ExtinctAnimal
{
    public int Id { get; set; }

    public string CommonName { get; set; } = string.Empty;
    public string? ScientificName { get; set; }
    public string? NameMeaning { get; set; }
    public string? Clade { get; set; }
    public string? Family { get; set; }
    public string? Group { get; set; }

    public string? Period { get; set; }
    public string? PeriodStage { get; set; }
    public decimal? LivedMyaMin { get; set; }
    public decimal? LivedMyaMax { get; set; }

    public string? Diet { get; set; }
    public string? Locomotion { get; set; }

    public decimal? LengthMmMin { get; set; }
    public decimal? LengthMmMax { get; set; }
    public decimal? HeightMmMin { get; set; }
    public decimal? HeightMmMax { get; set; }
    public decimal? WeightGramsMin { get; set; }
    public decimal? WeightGramsMax { get; set; }
    public decimal? WingspanMmMin { get; set; }
    public decimal? WingspanMmMax { get; set; }

    public List<string> FossilAreas { get; set; } = new();
    public string? FossilRegion { get; set; }
    public int? DiscoveredYear { get; set; }
    public int? ExtinctYear { get; set; }
    public string? NamedBy { get; set; }

    public List<string> UnknownFacts { get; set; } = new();
    public string? Profile { get; set; }
    public string? SourceUrl { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<AnimalFactSource>? FactSources { get; set; }

    public string? ThumbnailUrl { get; set; }
    public MediaPresentation? Thumbnail { get; set; }
    public int? ThumbnailFocusX { get; set; }
    public int? ThumbnailFocusY { get; set; }

    [JsonIgnore]
    public string? UnknownFactsJson
    {
        get => null;
        set => UnknownFacts = string.IsNullOrWhiteSpace(value)
            ? []
            : JsonSerializer.Deserialize<List<string>>(value) ?? [];
    }

    [JsonIgnore] public string? ThumbnailContentHash { get; set; }
    [JsonIgnore] public string? ThumbnailVariantWidths { get; set; }
    [JsonIgnore] public int? ThumbnailWidth { get; set; }
    [JsonIgnore] public int? ThumbnailHeight { get; set; }

    public string Status { get; set; } = string.Empty;
    public string SubmittedBy { get; set; } = string.Empty;
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
