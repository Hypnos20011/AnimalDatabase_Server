namespace AnimalDatabase.Api.Models;

public sealed class DinosaurAiTextDraftRequest
{
    public string? Name { get; set; }
    public string? CommonName { get; set; }
    public string? ScientificName { get; set; }
    public string? Clade { get; set; }
    public string? Profile { get; set; }
    public string? FunFact { get; set; }
}

public sealed record DinosaurAiTextDraftResponse(
    string? Profile,
    string? FunFact,
    string? CommonName,
    string? ScientificName,
    IReadOnlyList<AiTextDraftSource> Sources,
    bool NoGoodSources,
    string? Message,
    IReadOnlyList<string> Warnings);
