namespace AnimalDatabase.Api.Models;

public sealed class ExtinctAnimalThumbnailCandidate
{
    public string? Url { get; set; }
    public string? Attribution { get; set; }
    public string? SourcePageUrl { get; set; }
    public string? LicenseName { get; set; }
    public string? LicenseUrl { get; set; }
}

public sealed class ExtinctAnimalWikipediaDraft
{
    public string? CommonName { get; set; }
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
    public string? Profile { get; set; }
    public string? SourceUrl { get; set; }
    public ExtinctAnimalThumbnailCandidate? Thumbnail { get; set; }
    public List<string> Warnings { get; set; } = [];
}
