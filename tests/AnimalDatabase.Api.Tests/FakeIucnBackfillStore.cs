using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

internal sealed class FakeIucnBackfillStore : IIucnBackfillStore
{
    public Dictionary<int, IucnBackfillAnimal> Animals { get; } = [];
    public List<IucnStatusWrite> Writes { get; } = [];
    public int SnapshotCalls { get; private set; }
    public string? LatestVersion { get; set; }

    public Task<IucnBackfillAnimal?> GetAnimalAsync(int id, CancellationToken cancellationToken) =>
        Task.FromResult(Animals.TryGetValue(id, out var animal) ? Clone(animal) : null);

    public Task<IReadOnlyList<IucnBackfillAnimal>> GetAnimalsForBackfillAsync(CancellationToken cancellationToken)
    {
        SnapshotCalls++;
        IReadOnlyList<IucnBackfillAnimal> snapshot = Animals.Values.OrderBy(animal => animal.Id)
            .Select(Clone).ToList();
        return Task.FromResult(snapshot);
    }

    public Task<bool> UpdateIucnStatusAsync(int id, int? taxonId, string status, int assessmentId,
        int? assessmentYear, string version, CancellationToken cancellationToken)
    {
        if (!Animals.TryGetValue(id, out var animal)
            || taxonId is not null && animal.IucnTaxonId is not null && animal.IucnTaxonId != taxonId)
        {
            return Task.FromResult(false);
        }

        var storedTaxonId = animal.IucnTaxonId ?? taxonId;
        if (animal.IucnStatus == status && animal.IucnTaxonId == storedTaxonId
            && animal.IucnStatusSource == "iucn-red-list" && animal.IucnAssessmentId == assessmentId
            && animal.IucnAssessmentYear == assessmentYear && animal.IucnRedListVersion == version)
        {
            return Task.FromResult(false);
        }

        Writes.Add(new IucnStatusWrite(id, taxonId, status, assessmentId, assessmentYear, version,
            animal.IucnTaxonId is null));
        animal.IucnTaxonId = storedTaxonId;
        animal.IucnStatus = status;
        animal.IucnStatusSource = "iucn-red-list";
        animal.IucnAssessmentId = assessmentId;
        animal.IucnAssessmentYear = assessmentYear;
        animal.IucnRedListVersion = version;
        return Task.FromResult(true);
    }

    public Task<string?> GetLatestRedListVersionAsync(CancellationToken cancellationToken) =>
        Task.FromResult(LatestVersion);

    private static IucnBackfillAnimal Clone(IucnBackfillAnimal animal) => new()
    {
        Id = animal.Id,
        ScientificName = animal.ScientificName,
        IsDomesticated = animal.IsDomesticated,
        IucnStatus = animal.IucnStatus,
        IucnTaxonId = animal.IucnTaxonId,
        IucnStatusSource = animal.IucnStatusSource,
        IucnAssessmentId = animal.IucnAssessmentId,
        IucnAssessmentYear = animal.IucnAssessmentYear,
        IucnRedListVersion = animal.IucnRedListVersion
    };
}

internal sealed record IucnStatusWrite(int Id, int? TaxonId, string Status, int AssessmentId, int? AssessmentYear,
    string Version, bool TaxonIdWasNull);