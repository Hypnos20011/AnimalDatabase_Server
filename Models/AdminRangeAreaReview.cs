using System.Text.Json.Serialization;

namespace AnimalDatabase.Api.Models;

public sealed record AdminRangeAreaReviewResponse(
    IReadOnlyList<RangeAreaReviewItem> LegacyOceania,
    IReadOnlyList<RangeAreaReviewItem> AsiaReview);

public sealed record RangeAreaReviewItem(
    int Id,
    string CommonName,
    string? ScientificName,
    string Status,
    IReadOnlyList<string> RangeAreas,
    string? RangeRegion,
    string? RangeKind,
    string? EndemicTo)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? MentionsSoutheastAsia { get; init; }
}