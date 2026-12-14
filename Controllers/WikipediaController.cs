using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.RateLimiting;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/wikipedia")]
public class WikipediaController : ControllerBase
{
    private readonly EolClient _eol;
    private readonly IIucnStatusService _iucnStatusService;
    private readonly IRangeSuggestionService _rangeSuggestionService;
    private readonly WikipediaImporter _importer;
    private readonly ILogger<WikipediaController> _logger;
    private readonly ITraitDatasetStore _traitDatasetStore;

    public WikipediaController(WikipediaImporter importer, ITraitDatasetStore traitDatasetStore, EolClient eol,
        IIucnStatusService iucnStatusService, IRangeSuggestionService rangeSuggestionService,
        ILogger<WikipediaController> logger)
    {
        _importer = importer;
        _traitDatasetStore = traitDatasetStore;
        _eol = eol;
        _iucnStatusService = iucnStatusService;
        _rangeSuggestionService = rangeSuggestionService;
        _logger = logger;
    }

    [HttpGet("import")]
    [EnableRateLimiting(RateLimitPolicies.WikipediaImport)]
    [RequireRole(Role.Tester)]
    public async Task<ActionResult<WikipediaImportResult>> Import([FromQuery] string q,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length > 300)
        {
            return BadRequest("Type an animal name or paste a Wikipedia link.");
        }

        try
        {
            var isLink = q.Contains("wikipedia.org", StringComparison.OrdinalIgnoreCase);
            if (isLink && !WikipediaImporter.TryParseUrl(q, out _, out _))
            {
                return BadRequest("That isn't a Wikipedia article link.");
            }

            var result = isLink && WikipediaImporter.TryParseUrl(q, out var language, out var title)
                ? await _importer.ImportAsync(language, title)
                : await _importer.ImportByNameAsync(q);
            if (result is null)
            {
                return NotFound("Couldn't find a Wikipedia article for that.");
            }

            if (result.ScientificName is not null)
            {
                IReadOnlyList<TraitDatasetMatch> datasets;
                try
                {
                    datasets = await _traitDatasetStore.FindByScientificNameAsync(result.ScientificName,
                        cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _logger.LogWarning("Trusted dataset lookup failed ({ExceptionType}); skipping trusted datasets",
                        exception.GetType().Name);
                    datasets = [];
                }

                TrustedDatasetMerger.Apply(result, datasets);
                var existingSourceFacts = result.FactSources.Select(source => source.Fact)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var missingLength = result.LengthMmMin is null && result.LengthMmMax is null;
                var missingWeight = result.WeightGramsMin is null && result.WeightGramsMax is null;
                var missingLifespan = result.LifespanMonthsMin is null && result.LifespanMonthsMax is null;
                if (missingLength || missingWeight || missingLifespan)
                {
                    var rangeText = await _eol.FindRangeTextAsync(result.ScientificName);
                    if (rangeText is not null)
                    {
                        TraitMerger.FillMissing(result, EolTextParser.Parse(rangeText), "EOL");
                        TrustedDatasetMerger.AddEolSources(result, existingSourceFacts);
                    }
                }

            }

            if (_iucnStatusService.TokenConfigured)
            {
                var fallback = (result.IucnStatus, result.IucnTaxonId, result.IucnStatusSource,
                    result.IucnAssessmentYear);
                try
                {
                    await _iucnStatusService.EnrichImportAsync(result, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    result.IucnStatus = fallback.IucnStatus;
                    result.IucnTaxonId = fallback.IucnTaxonId;
                    result.IucnStatusSource = fallback.IucnStatusSource;
                    result.IucnAssessmentYear = fallback.IucnAssessmentYear;
                    _logger.LogWarning(
                        "IUCN import enrichment failed ({ExceptionType}); retaining the imported status",
                        exception.GetType().Name);
                }
            }

            try
            {
                var range = await _rangeSuggestionService.GetSuggestionAsync(result,
                    _iucnStatusService.TokenConfigured, cancellationToken);
                result.RangeSuggestion = range.Suggestion;
                result.RangeSourcesTried = range.SourcesTried.ToList();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("Range import suggestion was cancelled");
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning("Range import suggestion failed ({ExceptionType}); retaining the imported range",
                    exception.GetType().Name);
            }

            return Ok(result);
        }
        catch (WikipediaNonAnimalException)
        {
            return UnprocessableEntity("That article isn't about an animal.");
        }
        catch (HttpRequestException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, "Could not reach Wikipedia.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return StatusCode(StatusCodes.Status504GatewayTimeout, "Wikipedia took too long to answer.");
        }
    }

}