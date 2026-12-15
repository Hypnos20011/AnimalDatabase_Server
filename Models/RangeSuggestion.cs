namespace AnimalDatabase.Api.Models;

public sealed class RangeSuggestion
{
    public string SourceKind { get; set; } = string.Empty;
    public string? DatasetKey { get; set; }
    public string Label { get; set; } = string.Empty;
    public string? SourceUrl { get; set; }
    public string? Detail { get; set; }
    public List<string> Countries { get; set; } = [];
    public int CountryCount { get; set; }
    public List<string> Areas { get; set; } = [];
    public string? SuggestedRangeKind { get; set; }
    public string? SuggestedRangeRegion { get; set; }
    public List<string> Warnings { get; set; } = [];
    public RangeSuggestionAttribution? Attribution { get; set; }
}

public sealed class RangeSuggestionAttribution
{
    public string? LicenceName { get; set; }
    public string? LicenceUrl { get; set; }
    public string? Citation { get; set; }
    public bool NonCommercialOnly { get; set; }
    public List<RangeSuggestionAttributionSource> SupplementalSources { get; set; } = [];
}

public sealed class RangeSuggestionAttributionSource
{
    public string Label { get; set; } = string.Empty;
    public string? SourceUrl { get; set; }
    public string? LicenceName { get; set; }
    public string? LicenceUrl { get; set; }
    public string? Citation { get; set; }
}

public sealed class RangeSourceTried
{
    public string Source { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public string? Reason { get; set; }
}