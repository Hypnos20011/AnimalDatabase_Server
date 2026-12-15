namespace AnimalDatabase.Api.Models;

public sealed class ExtinctAnimalSuggestionFields
{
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
    public List<string> FossilAreas { get; set; } = [];
    public string? FossilRegion { get; set; }
}

public sealed class ExtinctAnimalSuggestionResponse
{
    public string ScientificName { get; set; } = string.Empty;
    public string Source { get; set; } = "paleobiodb";
    public string? SourceUrl { get; set; }
    public bool Found { get; set; }
    public ExtinctAnimalSuggestionFields Suggestions { get; set; } = new();
    public List<AnimalFactSource> FactSources { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
}
