using System.Text.RegularExpressions;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.RateLimiting;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/images/commons-candidates")]
public sealed class CommonsCandidatesController : ControllerBase
{
    private static readonly Regex CursorPattern = new(@"^[A-Za-z0-9._-]{1,600}$", RegexOptions.CultureInvariant);
    private readonly IReadOnlyDictionary<string, IPhotoCandidateProvider> _providers;

    public CommonsCandidatesController(IEnumerable<IPhotoCandidateProvider> providers)
    {
        _providers = providers.ToDictionary(provider => provider.Source, StringComparer.OrdinalIgnoreCase);
    }

    [HttpGet]
    [RequireRole(Role.Tester)]
    [EnableRateLimiting(RateLimitPolicies.CommonsCandidates)]
    public async Task<ActionResult<CommonsPhotoCandidatesResponse>> Get([FromQuery] string? scientificName,
        [FromQuery] string? cursor, [FromQuery] int? animalId, [FromQuery] string? source,
        CancellationToken cancellationToken)
    {
        if (scientificName is null)
        {
            return BadRequest("Enter a scientific name first.");
        }

        if (cursor is not null && !CursorPattern.IsMatch(cursor))
        {
            return BadRequest(CommonsPhotoCandidates.InvalidCursorMessage);
        }

        var selectedSource = string.IsNullOrWhiteSpace(source) ? "commons" : source;
        if (!_providers.TryGetValue(selectedSource, out var provider))
        {
            return BadRequest("Choose a supported photo source.");
        }

        try
        {
            return Ok(await provider.GetAsync(scientificName, cursor, animalId, HttpContext.GetViewerRole(),
                cancellationToken));
        }
        catch (ImageCreditLookupException exception)
        {
            return StatusCode(exception.StatusCode, exception.Message);
        }
    }
}