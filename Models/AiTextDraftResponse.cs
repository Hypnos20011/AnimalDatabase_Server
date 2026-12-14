namespace AnimalDatabase.Api.Models;

public sealed record AiTextDraftSource(string Title, string Url);

public sealed record AiTextDraftResponse(
    string? Profile,
    string? FunFact,
    string? CommonName,
    string? ScientificName,
    IReadOnlyList<AiTextDraftSource> Sources,
    bool NoGoodSources,
    string? Message,
    IReadOnlyList<string> Warnings,
    string? DangerLevel,
    string? ActivityPattern,
    string? Skittishness,
    bool? HandlingOk);