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
    private static readonly HashSet<string> MarineHabitatTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ocean", "deep sea", "coral reef", "coast", "mangroves"
    };
    private readonly AnAgeSource _anAge;
    private readonly EolClient _eol;
    private readonly IIucnStatusService _iucnStatusService;
    private readonly WikipediaImporter _importer;
    private readonly ILogger<WikipediaController> _logger;
    private readonly SeaLifeBaseSource _seaLifeBase;

    public WikipediaController(WikipediaImporter importer, AnAgeSource anAge, SeaLifeBaseSource seaLifeBase,
        EolClient eol, IIucnStatusService iucnStatusService, ILogger<WikipediaController> logger)
    {
        _importer = importer;
        _anAge = anAge;
        _seaLifeBase = seaLifeBase;
        _eol = eol;
        _iucnStatusService = iucnStatusService;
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
                var traits = _anAge.Find(result.ScientificName);
                if (traits is not null)
                {
                    TraitMerger.FillMissing(result, traits, "AnAge");
                }

                if (ShouldUseSeaLifeBase(result))
                {
                    var seaTraits = _seaLifeBase.Find(result.ScientificName);
                    if (seaTraits is not null)
                    {
                        TraitMerger.FillMissing(result, seaTraits, "FishBase/SeaLifeBase");
                    }
                }

                var missingLength = result.LengthMmMin is null && result.LengthMmMax is null;
                var missingWeight = result.WeightGramsMin is null && result.WeightGramsMax is null;
                var missingLifespan = result.LifespanMonthsMin is null && result.LifespanMonthsMax is null;
                if (missingLength || missingWeight || missingLifespan)
                {
                    var rangeText = await _eol.FindRangeTextAsync(result.ScientificName);
                    if (rangeText is not null)
                    {
                        TraitMerger.FillMissing(result, EolTextParser.Parse(rangeText), "EOL");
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
        catch (TaskCanceledException)
        {
            return StatusCode(StatusCodes.Status504GatewayTimeout, "Wikipedia took too long to answer.");
        }
    }

    internal static bool ShouldUseSeaLifeBase(WikipediaImportResult result)
    {
        if (string.Equals(result.TaxonomicClass, "fish", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.Equals(result.TaxonomicClass, "invertebrate", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var habitatTypes = result.SuggestedHabitatTypes.Count > 0
            ? result.SuggestedHabitatTypes
            : HabitatTypeMapper.Suggest(result.Habitat);
        return habitatTypes.Any(MarineHabitatTypes.Contains);
    }
}