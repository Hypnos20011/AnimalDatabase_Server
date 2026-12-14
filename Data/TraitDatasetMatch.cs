namespace AnimalDatabase.Api.Data;

public sealed class TraitDatasetMatch
{
    public string DatasetKey { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string? SourceUrl { get; set; }
    public string? LicenceName { get; set; }
    public string? LicenceUrl { get; set; }
    public string? Citation { get; set; }
    public bool NonCommercialOnly { get; set; }
    public decimal? LengthMm { get; set; }
    public string? LengthKind { get; set; }
    public decimal? MassGrams { get; set; }
    public string? MassKind { get; set; }
    public decimal? LifespanMonths { get; set; }
    public string? LifespanOrigin { get; set; }
    public string? DataQuality { get; set; }
}