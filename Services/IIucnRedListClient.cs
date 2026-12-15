namespace AnimalDatabase.Api.Services;

public interface IIucnRedListClient
{
    Task<IucnApiResult<string>> GetRedListVersionAsync(CancellationToken cancellationToken = default);

    Task<IucnApiResult<IucnTaxonData>> GetTaxonBySisIdAsync(int sisId,
        CancellationToken cancellationToken = default);

    Task<IucnApiResult<IucnTaxonData>> FindTaxonByScientificNameAsync(string scientificName,
        CancellationToken cancellationToken = default);

    Task<IucnApiResult<IucnAssessmentRangeData>> GetAssessmentAsync(int assessmentId,
        CancellationToken cancellationToken = default);
}

public enum IucnApiOutcome
{
    Found,
    NotFound,
    Unauthorized,
    RateLimited,
    Unavailable
}

public sealed record IucnApiResult<T>(IucnApiOutcome Outcome, T? Value = default);

public sealed record IucnTaxonData(
    int? SisId,
    string? ScientificName,
    string? KingdomName,
    IReadOnlyList<IucnAssessmentData> Assessments);

public sealed record IucnAssessmentData(
    int? AssessmentId,
    string? YearPublished,
    bool Latest,
    bool PossiblyExtinct,
    string? CategoryCode,
    DateTimeOffset? AssessmentDate,
    IReadOnlyList<string> ScopeCodes);

public sealed record IucnAssessmentRangeData(
    int? AssessmentId,
    int? YearPublished,
    string? Url,
    IReadOnlyList<IucnAssessmentLocation> Locations,
    IReadOnlyList<IucnFaoArea> Faos);

public sealed record IucnAssessmentLocation(
    bool? IsEndemic,
    string? Origin,
    string? Presence,
    string? Code,
    string? Description);

public sealed record IucnFaoArea(string? Code, string? Description);