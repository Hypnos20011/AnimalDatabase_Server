using System.Collections.Concurrent;
using System.Globalization;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Services;

public sealed class IucnStatusService : IIucnStatusService
{
    private static readonly TimeSpan VersionFailureRetry = TimeSpan.FromMinutes(10);
    private readonly IucnUnauthorizedBreaker _breaker;
    private readonly IIucnRedListClient _client;
    private readonly ConcurrentDictionary<string, byte> _loggedUnmappedCodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<IucnStatusService> _logger;
    private readonly IucnSettings _settings;
    private readonly IIucnBackfillStore _store;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _versionLock = new(1, 1);
    private string? _cachedVersion;
    private IucnApiOutcome? _lastVersionFailure;
    private DateTimeOffset _versionRefreshAt;

    public IucnStatusService(IIucnBackfillStore store, IIucnRedListClient client,
        IucnUnauthorizedBreaker breaker, IOptions<IucnSettings> settings, ILogger<IucnStatusService> logger,
        TimeProvider timeProvider)
    {
        _store = store;
        _client = client;
        _breaker = breaker;
        _settings = settings.Value;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public bool TokenConfigured => _settings.TokenConfigured;

    public async Task<string?> GetCurrentRedListVersionAsync(CancellationToken cancellationToken)
    {
        if (!TokenConfigured)
        {
            return null;
        }

        if (_breaker.IsOpen)
        {
            _lastVersionFailure = IucnApiOutcome.Unauthorized;
            return _cachedVersion;
        }

        await _versionLock.WaitAsync(cancellationToken);
        try
        {
            var now = _timeProvider.GetUtcNow();
            if (now < _versionRefreshAt)
            {
                return _cachedVersion;
            }

            var result = await _client.GetRedListVersionAsync(cancellationToken);
            if (result.Outcome == IucnApiOutcome.Found && !string.IsNullOrWhiteSpace(result.Value))
            {
                _cachedVersion = result.Value;
                _lastVersionFailure = null;
                _versionRefreshAt = now + TimeSpan.FromHours(Math.Max(0, _settings.VersionCacheHours));
            }
            else
            {
                _lastVersionFailure = result.Outcome;
                _versionRefreshAt = now + VersionFailureRetry;
            }

            return _cachedVersion;
        }
        finally
        {
            _versionLock.Release();
        }
    }

    public async Task EnrichImportAsync(WikipediaImportResult result, CancellationToken cancellationToken = default)
    {
        if (!TokenConfigured)
        {
            return;
        }

        if (_breaker.IsOpen)
        {
            return;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            IucnTaxonData? taxon;
            if (result.IucnTaxonId is { } taxonId)
            {
                var lookup = await _client.GetTaxonBySisIdAsync(taxonId, budget.Token);
                LogImportLookupFailure(lookup.Outcome);
                taxon = lookup.Outcome == IucnApiOutcome.Found ? lookup.Value : null;
            }
            else
            {
                if (!IucnScientificName.TryParse(result.ScientificName, out _))
                {
                    return;
                }

                var lookup = await _client.FindTaxonByScientificNameAsync(result.ScientificName!, budget.Token);
                LogImportLookupFailure(lookup.Outcome);
                taxon = lookup.Outcome == IucnApiOutcome.Found && IsExactAnimalMatch(lookup.Value,
                    result.ScientificName!)
                    ? lookup.Value
                    : null;
            }

            if (taxon is null)
            {
                return;
            }

            var assessment = IucnAssessmentPicker.Pick(taxon.Assessments);
            if (assessment?.AssessmentId is not { } assessmentId)
            {
                return;
            }

            result.IucnAssessmentId = assessmentId;
            result.IucnRedListVersion = _cachedVersion;
            if (!IucnStatusMapper.TryMap(assessment.CategoryCode, out var status))
            {
                return;
            }

            result.IucnTaxonId ??= taxon.SisId;
            result.IucnStatus = status;
            result.IucnStatusSource = "iucn-red-list";
            result.IucnAssessmentYear = ParseYear(assessment.YearPublished);
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            _logger.LogWarning("IUCN import enrichment exceeded its time budget; retaining the imported status");
        }
        catch (Exception exception)
        {
            _logger.LogWarning("IUCN import enrichment failed ({ExceptionType}); retaining the imported status",
                exception.GetType().Name);
        }
    }

    public async Task<IucnRefreshResult> RefreshAnimalAsync(int id, bool force,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!TokenConfigured)
            {
                return new IucnRefreshResult(IucnRefreshOutcome.Failed, ProblemReason: "IUCN token is not configured");
            }

            if (_breaker.IsOpen)
            {
                return new IucnRefreshResult(IucnRefreshOutcome.Unauthorized,
                    ProblemReason: "IUCN rejected the configured token");
            }

            var animal = await _store.GetAnimalAsync(id, cancellationToken);
            if (animal is null)
            {
                return new IucnRefreshResult(IucnRefreshOutcome.Failed, ProblemReason: "Animal was not found");
            }


            var version = await GetCurrentRedListVersionAsync(cancellationToken);
            if (version is null)
            {
                return _lastVersionFailure switch
                {
                    IucnApiOutcome.Unauthorized => new IucnRefreshResult(IucnRefreshOutcome.Unauthorized,
                        ProblemReason: "IUCN rejected the configured token"),
                    IucnApiOutcome.RateLimited => new IucnRefreshResult(IucnRefreshOutcome.RateLimited,
                        ProblemReason: "IUCN rate limited the request"),
                    _ => new IucnRefreshResult(IucnRefreshOutcome.Failed,
                        ProblemReason: "The current Red List version is unavailable")
                };
            }

            if (!force && animal.IucnStatusSource == "iucn-red-list" && animal.IucnRedListVersion == version)
            {
                return new IucnRefreshResult(IucnRefreshOutcome.AlreadyCurrent);
            }

            var lookup = await GetTaxonDataAsync(animal, cancellationToken);
            if (lookup.Result is { } failedResult)
            {
                return failedResult;
            }

            var taxon = lookup.Taxon;
            if (taxon is null)
            {
                return new IucnRefreshResult(IucnRefreshOutcome.Failed,
                    ProblemReason: "The Red List response did not contain a taxon");
            }

            var assessment = IucnAssessmentPicker.Pick(taxon.Assessments);
            if (assessment is null)
            {
                return new IucnRefreshResult(IucnRefreshOutcome.NotAssessed);
            }

            if (!IucnStatusMapper.TryMap(assessment.CategoryCode, out var status))
            {
                var code = assessment.CategoryCode ?? "(missing)";
                if (_loggedUnmappedCodes.TryAdd(code, 0))
                {
                    _logger.LogWarning("IUCN category code {CategoryCode} is not mapped", code);
                }

                return new IucnRefreshResult(IucnRefreshOutcome.Unmapped,
                    ProblemReason: "The Red List category code is not mapped", CategoryCode: assessment.CategoryCode,
                    TaxonIdResolved: false);
            }

            if (assessment.AssessmentId is not { } assessmentId)
            {
                return new IucnRefreshResult(IucnRefreshOutcome.NotAssessed,
                    TaxonIdResolved: false);
            }

            var assessmentYear = ParseYear(assessment.YearPublished);
            var statusChanged = !string.Equals(animal.IucnStatus, status, StringComparison.Ordinal);
            var alreadyMatches = !statusChanged
                                 && animal.IucnStatusSource == "iucn-red-list"
                                 && animal.IucnAssessmentId == assessmentId
                                 && animal.IucnAssessmentYear == assessmentYear
                                 && animal.IucnRedListVersion == version
                                 && (lookup.ResolvedTaxonId is null || animal.IucnTaxonId == lookup.ResolvedTaxonId);
            if (alreadyMatches)
            {
                return new IucnRefreshResult(IucnRefreshOutcome.Unchanged,
                    TaxonIdResolved: lookup.TaxonIdResolved);
            }

            var stored = await _store.UpdateIucnStatusAsync(id, lookup.ResolvedTaxonId, status, assessmentId,
                assessmentYear, version, cancellationToken);
            if (!stored)
            {
                return new IucnRefreshResult(IucnRefreshOutcome.Unchanged,
                    TaxonIdResolved: lookup.TaxonIdResolved);
            }

            return new IucnRefreshResult(statusChanged ? IucnRefreshOutcome.StatusChanged : IucnRefreshOutcome.Updated,
                animal.IucnStatus, status, assessmentYear, TaxonIdResolved: lookup.TaxonIdResolved);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning("IUCN refresh failed for animal {AnimalId} ({ExceptionType})", id,
                exception.GetType().Name);
            return new IucnRefreshResult(IucnRefreshOutcome.Failed, ProblemReason: "IUCN refresh failed");
        }
    }

    private async Task<(IucnTaxonData? Taxon, IucnRefreshResult? Result, int? ResolvedTaxonId, bool TaxonIdResolved)>
        GetTaxonDataAsync(IucnBackfillAnimal animal, CancellationToken cancellationToken)
    {
        if (animal.IucnTaxonId is { } existingTaxonId)
        {
            var existing = await _client.GetTaxonBySisIdAsync(existingTaxonId, cancellationToken);
            return FromClientResult(existing, null, false);
        }

        if (!IucnScientificName.TryParse(animal.ScientificName, out _))
        {
            return (null, new IucnRefreshResult(IucnRefreshOutcome.NoTaxonId,
                ProblemReason: "Scientific name is not a species-level name"), null, false);
        }

        var result = await _client.FindTaxonByScientificNameAsync(animal.ScientificName!, cancellationToken);
        if (result.Outcome != IucnApiOutcome.Found)
        {
            return FromClientResult(result, null, false);
        }

        if (!IsExactAnimalMatch(result.Value, animal.ScientificName!))
        {
            return (null, new IucnRefreshResult(IucnRefreshOutcome.NoTaxonId,
                ProblemReason: "Scientific-name lookup did not match an animal taxon"), null, false);
        }

        var taxonId = result.Value!.SisId;
        if (taxonId is not > 0)
        {
            return (null, new IucnRefreshResult(IucnRefreshOutcome.NoTaxonId,
                ProblemReason: "Scientific-name lookup returned no taxon id"), null, false);
        }

        return (result.Value, null, taxonId.Value, true);
    }

    private static (IucnTaxonData? Taxon, IucnRefreshResult? Result, int? ResolvedTaxonId, bool TaxonIdResolved)
        FromClientResult(IucnApiResult<IucnTaxonData> result, int? resolvedTaxonId, bool taxonIdResolved)
    {
        if (result.Outcome == IucnApiOutcome.Found)
        {
            return (result.Value, null, resolvedTaxonId, taxonIdResolved);
        }

        return result.Outcome switch
        {
            IucnApiOutcome.NotFound => (null, new IucnRefreshResult(IucnRefreshOutcome.NoTaxonId,
                ProblemReason: "IUCN could not find this taxon"), null, false),
            IucnApiOutcome.Unauthorized => (null, new IucnRefreshResult(IucnRefreshOutcome.Unauthorized,
                ProblemReason: "IUCN rejected the configured token"), null, false),
            IucnApiOutcome.RateLimited => (null, new IucnRefreshResult(IucnRefreshOutcome.RateLimited,
                ProblemReason: "IUCN rate limited the request"), null, false),
            _ => (null, new IucnRefreshResult(IucnRefreshOutcome.Failed,
                ProblemReason: "IUCN request was unavailable"), null, false)
        };
    }

    private static bool IsExactAnimalMatch(IucnTaxonData? taxon, string searchedName)
    {
        return taxon?.SisId is > 0
               && string.Equals(taxon.KingdomName, "ANIMALIA", StringComparison.OrdinalIgnoreCase)
               && string.Equals(taxon.ScientificName, searchedName, StringComparison.OrdinalIgnoreCase);
    }

    private void LogImportLookupFailure(IucnApiOutcome outcome)
    {
        if (outcome is IucnApiOutcome.Unavailable or IucnApiOutcome.Unauthorized or IucnApiOutcome.RateLimited)
        {
            _logger.LogWarning("IUCN import enrichment request ended with {Outcome}; retaining the imported status",
                outcome);
        }
    }

    private static int? ParseYear(string? year)
    {
        return int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedYear)
            ? parsedYear
            : null;
    }
}