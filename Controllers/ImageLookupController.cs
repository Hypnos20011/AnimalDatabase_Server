using AnimalDatabase.Api.Data;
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
    private readonly IAnimalRepository _repository;

    public ImageLookupController(IImageCreditLookup lookup, IAnimalRepository repository)
    {
        _lookup = lookup;
        _repository = repository;
    }

    [HttpGet]
    [RequireRole(Role.Tester)]
    [EnableRateLimiting(RateLimitPolicies.WikipediaImport)]
    public async Task<ActionResult<ImageCredit>> Get([FromQuery] string? url, [FromQuery] string? id,
        [FromQuery] int? animalId, CancellationToken cancellationToken)
    {
        var input = string.IsNullOrWhiteSpace(url) ? id : url;
        if (string.IsNullOrWhiteSpace(input))
        {
            return BadRequest("Paste a Wikimedia file link or an Openverse image link.");
        }

        try
        {
            var credit = await _lookup.LookupAsync(input, cancellationToken);
            var keys = AnimalImageIdentity.Keys(credit.Url, credit.OpenverseId);
            var usages = await _repository.FindUsedImagesAsync(keys, HttpContext.GetViewerRole(), animalId,
                cancellationToken);
            credit.UsedOnAnimal = keys.Select(key => usages.GetValueOrDefault(key))
                .FirstOrDefault(usage => usage is not null);
            return Ok(credit);
        }
        catch (ImageCreditLookupException exception)
        {
            return StatusCode(exception.StatusCode, exception.Message);
        }
    }
}