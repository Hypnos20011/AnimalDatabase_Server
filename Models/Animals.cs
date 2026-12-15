using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnimalDatabase.Api.Models;

public class Animal
{
    public int Id { get; set; }

    public string CommonName { get; set; } = string.Empty;
    public string? ScientificName { get; set; }
    public string? Family { get; set; }

    public string? TaxonomicClass { get; set; }
    public decimal? LengthMmMin { get; set; }
    public decimal? LengthMmMax { get; set; }
    public decimal? WingspanMmMin { get; set; }
    public decimal? WingspanMmMax { get; set; }
    public decimal? LegSpanMmMin { get; set; }
    public decimal? LegSpanMmMax { get; set; }
    public decimal? HeightMmMin { get; set; }
    public decimal? HeightMmMax { get; set; }

    public decimal? WeightGramsMin { get; set; }
    public decimal? WeightGramsMax { get; set; }

    public decimal? LifespanMonthsMin { get; set; }
    public decimal? LifespanMonthsMax { get; set; }

    public string? IucnStatus { get; set; }
    public int? IucnTaxonId { get; set; }
    [JsonIgnore] public int? IucnAssessmentId { get; set; }
    public string? IucnStatusSource { get; set; }
    public int? IucnAssessmentYear { get; set; }
    public string? IucnRedListVersion { get; set; }

    public string? IucnAssessmentUrl => IucnStatusSource == "iucn-red-list" && IucnTaxonId is not null
                                                                            && IucnAssessmentId is not null
        ? $"https://www.iucnredlist.org/species/{IucnTaxonId}/{IucnAssessmentId}"
        : null;

    public string? Habitat { get; set; }
    public List<string> HabitatTypes { get; set; } = new();
    public List<string> RangeAreas { get; set; } = new();
    public string? RangeRegion { get; set; }
    public string? DangerLevel { get; set; }
    public string? ActivityPattern { get; set; }
    public string? Skittishness { get; set; }
    public bool? HandlingOk { get; set; }
    public string? RangeKind { get; set; }

    [JsonIgnore]
    public string? RangeKindStorage
    {
        get => RangeKindCatalog.ToStorage(RangeKind);
        set => RangeKind = RangeKindCatalog.ToJson(value);
    }

    public bool? IsEndemic => RangeKind == RangeKindCatalog.EndemicTo ? true : null;
    public string? EndemicTo => RangeKind == RangeKindCatalog.EndemicTo ? RangeRegion : null;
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