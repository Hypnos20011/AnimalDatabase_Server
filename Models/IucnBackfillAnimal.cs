namespace AnimalDatabase.Api.Models;

public sealed class IucnBackfillAnimal
{
    public int Id { get; set; }
    public string? ScientificName { get; set; }
    public bool IsDomesticated { get; set; }
    public string? IucnStatus { get; set; }
    public int? IucnTaxonId { get; set; }
    public string? IucnStatusSource { get; set; }
    public int? IucnAssessmentId { get; set; }
    public int? IucnAssessmentYear { get; set; }
    public string? IucnRedListVersion { get; set; }
}
