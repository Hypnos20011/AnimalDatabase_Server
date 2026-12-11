using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.RateLimiting;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/ai/text-draft")]
[RequireRole(Role.Admin)]
[EnableRateLimiting(RateLimitPolicies.AiTextDraft)]
public sealed class AiTextDraftController(IAiTextDrafts drafts) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<AiTextDraftResponse>> Post([FromBody] AiTextDraftRequest request,
        CancellationToken cancellationToken)
    {
        var validationMessage = ValidateAndTrim(request);
        if (validationMessage is not null)
        {
            return BadRequest(validationMessage);
        }

        try
        {
            return Ok(await drafts.DraftAsync(request, cancellationToken));
        }
        catch (AiDraftException exception)
        {
            return StatusCode(exception.StatusCode, exception.Message);
        }
    }

    private static string? ValidateAndTrim(AiTextDraftRequest request)
    {
        if (new[] { request.Name, request.CommonName, request.ScientificName, request.TaxonomicClass }
            .Any(value => value?.Any(char.IsControl) == true))
        {
            return "That name has characters we can't use.";
        }

        request.Name = request.Name?.Trim();
        request.CommonName = request.CommonName?.Trim();
        request.ScientificName = request.ScientificName?.Trim();
        request.TaxonomicClass = request.TaxonomicClass?.Trim();

        if (string.IsNullOrWhiteSpace(request.Name) && string.IsNullOrWhiteSpace(request.CommonName) &&
            string.IsNullOrWhiteSpace(request.ScientificName))
        {
            return "Enter an animal name first.";
        }

        return request.Name?.Length > 120 || request.CommonName?.Length > 120 ||
               request.ScientificName?.Length > 120 || request.TaxonomicClass?.Length > 60
            ? "That name is too long."
            : null;
    }
}