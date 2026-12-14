using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

internal sealed class FakeIucnRedListClient : IIucnRedListClient
{
    public Queue<IucnApiResult<string>> VersionResults { get; } = new();
    public Queue<IucnApiResult<IucnTaxonData>> SisResults { get; } = new();
    public Queue<IucnApiResult<IucnTaxonData>> NameResults { get; } = new();
    public Queue<IucnApiResult<IucnAssessmentRangeData>> AssessmentResults { get; } = new();
    public List<int> SisIds { get; } = [];
    public List<string> ScientificNames { get; } = [];
    public List<int> AssessmentIds { get; } = [];
    public int VersionCalls { get; private set; }
    public Func<int, IucnApiResult<IucnTaxonData>>? SisResponse { get; set; }
    public Func<string, IucnApiResult<IucnTaxonData>>? NameResponse { get; set; }

    public Task<IucnApiResult<string>> GetRedListVersionAsync(CancellationToken cancellationToken = default)
    {
        VersionCalls++;
        return Task.FromResult(VersionResults.Count > 0
            ? VersionResults.Dequeue()
            : new IucnApiResult<string>(IucnApiOutcome.Found, "2026-2"));
    }

    public Task<IucnApiResult<IucnTaxonData>> GetTaxonBySisIdAsync(int sisId,
        CancellationToken cancellationToken = default)
    {
        SisIds.Add(sisId);
        return Task.FromResult(SisResponse?.Invoke(sisId) ?? (SisResults.Count > 0
            ? SisResults.Dequeue()
            : new IucnApiResult<IucnTaxonData>(IucnApiOutcome.Unavailable)));
    }

    public Task<IucnApiResult<IucnTaxonData>> FindTaxonByScientificNameAsync(string scientificName,
        CancellationToken cancellationToken = default)
    {
        ScientificNames.Add(scientificName);
        return Task.FromResult(NameResponse?.Invoke(scientificName) ?? (NameResults.Count > 0
            ? NameResults.Dequeue()
            : new IucnApiResult<IucnTaxonData>(IucnApiOutcome.Unavailable)));
    }

    public Task<IucnApiResult<IucnAssessmentRangeData>> GetAssessmentAsync(int assessmentId,
        CancellationToken cancellationToken = default)
    {
        AssessmentIds.Add(assessmentId);
        return Task.FromResult(AssessmentResults.Count > 0
            ? AssessmentResults.Dequeue()
            : new IucnApiResult<IucnAssessmentRangeData>(IucnApiOutcome.Unavailable));
    }
}