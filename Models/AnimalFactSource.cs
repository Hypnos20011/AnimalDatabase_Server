namespace AnimalDatabase.Api.Models;

public class AnimalFactSource
{
    public string Fact { get; set; } = string.Empty;
    public string SourceKind { get; set; } = string.Empty;
    public string? DatasetKey { get; set; }
    public string? Label { get; set; }
    public string? SourceUrl { get; set; }
    public string? Detail { get; set; }
    public string? LicenceName { get; set; }
    public string? LicenceUrl { get; set; }
    public string? Citation { get; set; }
    public bool? NonCommercialOnly { get; set; }
}