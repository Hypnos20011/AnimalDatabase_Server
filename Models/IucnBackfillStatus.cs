namespace AnimalDatabase.Api.Models;

public sealed class IucnBackfillStatus
{
    public string Status { get; set; } = "idle";
    public bool TokenConfigured { get; set; }
    public bool Force { get; set; }
    public int Total { get; set; }
    public int Examined { get; set; }
    public int Remaining { get; set; }
    public int Updated { get; set; }
    public int StatusChanged { get; set; }
    public int ResolvedTaxonIds { get; set; }
    public int NoTaxonId { get; set; }
    public int NotEvaluatedSkipped { get; set; }
    public int NotAssessed { get; set; }
    public int Unmapped { get; set; }
    public int Failed { get; set; }
    public string? StopReason { get; set; }
    public bool ChangesTruncated { get; set; }
    public bool UnmatchedTruncated { get; set; }
    public bool NotEvaluatedSkippedTruncated { get; set; }
    public bool ProblemsTruncated { get; set; }
    public List<IucnBackfillChange> Changes { get; set; } = new();
    public List<IucnBackfillProblem> Unmatched { get; set; } = new();
    public List<IucnBackfillProblem> NotEvaluatedSkippedAnimals { get; set; } = new();
    public List<IucnBackfillProblem> Problems { get; set; } = new();
}

public sealed class IucnBackfillChange
{
    public int AnimalId { get; set; }
    public string? ScientificName { get; set; }
    public string? From { get; set; }
    public string To { get; set; } = string.Empty;
    public int? AssessmentYear { get; set; }
}

public sealed class IucnBackfillProblem
{
    public int AnimalId { get; set; }
    public string? ScientificName { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? CategoryCode { get; set; }
}
