namespace AnimalDatabase.Api.Models;

public sealed class ExtinctAnimalNameRow
{
    public int Id { get; set; }
    public string CommonName { get; set; } = string.Empty;
    public string? ScientificName { get; set; }
    public string Status { get; set; } = string.Empty;
}

public sealed class ExtinctAnimalNameMatch
{
    public int Id { get; set; }
    public string CommonName { get; set; } = string.Empty;
    public string? ScientificName { get; set; }
    public string Status { get; set; } = string.Empty;
}

public sealed class ExtinctAnimalNameCheckResult
{
    public string ScientificName { get; set; } = string.Empty;
    public bool Blocked { get; set; }
    public string? Message { get; set; }
    public ExtinctAnimalNameMatch? Exact { get; set; }
    public List<ExtinctAnimalNameMatch> NearMatches { get; set; } = [];
}
