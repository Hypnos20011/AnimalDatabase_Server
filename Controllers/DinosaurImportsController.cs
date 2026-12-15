using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.RateLimiting;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/dinosaurs")]
public class DinosaurImportsController : ControllerBase
{
    private readonly IPaleobiologyDatabase _paleobiologyDatabase;
    private readonly IDinosaurRepository _repository;
    private readonly IDinosaurWikipediaDrafts _wikipedia;

    public DinosaurImportsController(IDinosaurRepository repository, IDinosaurWikipediaDrafts wikipedia,
        IPaleobiologyDatabase paleobiologyDatabase)
    {
        _repository = repository;
        _wikipedia = wikipedia;
        _paleobiologyDatabase = paleobiologyDatabase;
    }

    [HttpGet("check")]
    [RequireRole(Role.Tester)]
    public async Task<ActionResult<DinosaurNameCheckResult>> Check([FromQuery] string? scientificName,
        [FromQuery] int? excludeId)
    {
        if (string.IsNullOrWhiteSpace(scientificName) || scientificName.Trim().Length > 150)
        {
            return BadRequest("Enter a scientific name.");
        }

        var role = (Role)HttpContext.Items[RequireRoleAttribute.RoleItemKey]!;
        var names = await _repository.ListNamesAsync();
        return Ok(DinosaurNameMatcher.Match(scientificName, excludeId, names, AnimalVisibility.StatusesFor(role)));
    }

    [HttpGet("form-options")]
    public IActionResult FormOptions()
    {
        Response.Headers.CacheControl = "public, max-age=3600";
        return Ok(new
        {
            Periods = DinosaurPeriodCatalog.Allowed,
            Stages = DinosaurStageCatalog.Allowed,
            Diets = DinosaurDietCatalog.Allowed,
            Locomotion = DinosaurLocomotionCatalog.Allowed,
            Clades = DinosaurCladeCatalog.Allowed,
            FossilAreas = RangeAreaCatalog.Areas,
            UnknownFacts = DinosaurUnknownFactCatalog.Keys,
            Licenses = LicenseCatalog.Pickable,
            MaxImages = CreateDinosaurRequest.MaxImagesPerDinosaur,
            MaxFossilAreas = RangeAreaCatalog.MaxPerAnimal
        });
    }

    [HttpGet("import/wikipedia")]
    [RequireRole(Role.Tester)]
    [EnableRateLimiting(RateLimitPolicies.WikipediaImport)]
    public async Task<ActionResult<DinosaurWikipediaDraft>> ImportWikipedia([FromQuery] string? q,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length > 300)
        {
            return BadRequest("Type a dinosaur name or paste a Wikipedia link.");
        }

        try
        {
            var isLink = q.Contains("wikipedia.org", StringComparison.OrdinalIgnoreCase);
            if (isLink && !WikipediaImporter.TryParseUrl(q, out _, out _))
            {
                return BadRequest("That isn't a Wikipedia article link.");
            }

            var draft = await _wikipedia.ImportAsync(q, cancellationToken);
            return draft is null ? NotFound("Couldn't find a Wikipedia article for that.") : Ok(draft);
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

    [HttpGet("suggestions")]
    [RequireRole(Role.Tester)]
    [EnableRateLimiting(RateLimitPolicies.WikipediaImport)]
    public async Task<ActionResult<DinosaurSuggestionResponse>> Suggestions([FromQuery] string? scientificName,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(scientificName) || scientificName.Trim().Length > 150)
        {
            return BadRequest("Enter a scientific name.");
        }

        try
        {
            return Ok(await _paleobiologyDatabase.LookupAsync(scientificName, cancellationToken));
        }
        catch (HttpRequestException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, "Could not reach the Paleobiology Database.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return StatusCode(StatusCodes.Status504GatewayTimeout, "The Paleobiology Database took too long to answer.");
        }
    }
}
