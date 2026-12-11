namespace AnimalDatabase.Api.Models;

public sealed class AiTextDraftRequest
{
    public string? Name { get; set; }
    public string? CommonName { get; set; }
    public string? ScientificName { get; set; }
    public string? TaxonomicClass { get; set; }
}