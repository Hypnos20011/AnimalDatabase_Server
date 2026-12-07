using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.RateLimiting;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/images/lookup")]
public sealed class ImageLookupController : ControllerBase
{
    private readonly IImageCreditLookup _lookup;

    public ImageLookupController(IImageCreditLookup lookup)
    {
        _lookup = lookup;
    }

    [HttpGet]
    [RequireRole(Role.Tester)]
    [EnableRateLimiting(RateLimitPolicies.WikipediaImport)]
    public async Task<ActionResult<ImageCredit>> Get([FromQuery] string? url, [FromQuery] string? id,
        CancellationToken cancellationToken)
    {
        var input = string.IsNullOrWhiteSpace(url) ? id : url;
        if (string.IsNullOrWhiteSpace(input))
        {
            return BadRequest("Paste a Wikimedia file link or an Openverse image link.");
        }

        try
        {
            return Ok(await _lookup.LookupAsync(input, cancellationToken));
        }
        catch (ImageCreditLookupException exception)
        {
            return StatusCode(exception.StatusCode, exception.Message);
        }
    }
}