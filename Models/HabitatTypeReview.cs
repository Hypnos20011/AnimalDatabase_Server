namespace AnimalDatabase.Api.Models;

public sealed class HabitatTypeReviewAnimal
{
    public int Id { get; set; }
    public string CommonName { get; set; } = string.Empty;
    public string? ScientificName { get; set; }
    public string? Habitat { get; set; }
    public List<string> HabitatTypes { get; set; } = [];
}

public sealed class HabitatTypeReviewItem
{
    public int Id { get; set; }
    public string CommonName { get; set; } = string.Empty;
    public string? ScientificName { get; set; }
    public string? Habitat { get; set; }
    public List<string> CurrentHabitatTypes { get; set; } = [];
    public List<string> SuggestedNewTypes { get; set; } = [];
}

public sealed class AddHabitatTypesRequest
{
    public List<string>? HabitatTypes { get; set; }
}

public sealed class HabitatTypeReviewUpdate
{
    public int Id { get; set; }
    public List<string> HabitatTypes { get; set; } = [];
}

public enum HabitatTypeAppendStatus
{
    Added,
    NotFound,
    Conflict
}

public sealed record HabitatTypeAppendResult(
    HabitatTypeAppendStatus Status,
    IReadOnlyList<string> HabitatTypes,
    string? Message = null);