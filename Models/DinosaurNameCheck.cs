namespace AnimalDatabase.Api.Models;

public sealed class DinosaurNameRow
{
    public int Id { get; set; }
    public string CommonName { get; set; } = string.Empty;
    public string? ScientificName { get; set; }
    public string Status { get; set; } = string.Empty;
}

public sealed class DinosaurNameMatch
{
    public int Id { get; set; }
    public string CommonName { get; set; } = string.Empty;
    public string? ScientificName { get; set; }
    public string Status { get; set; } = string.Empty;
}

public sealed class DinosaurNameCheckResult
{
    public string ScientificName { get; set; } = string.Empty;
    public bool Blocked { get; set; }
    public string? Message { get; set; }
    public DinosaurNameMatch? Exact { get; set; }
    public List<DinosaurNameMatch> NearMatches { get; set; } = [];
}
