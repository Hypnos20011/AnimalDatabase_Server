using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.RateLimiting;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/extinct/ai/text-draft")]
[RequireRole(Role.Admin)]
[EnableRateLimiting(RateLimitPolicies.AiTextDraft)]
public sealed class ExtinctAnimalAiDraftController(IAiTextDrafts drafts) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<ExtinctAnimalAiTextDraftResponse>> Post([FromBody] ExtinctAnimalAiTextDraftRequest request,
        CancellationToken cancellationToken)
    {
        var validationMessage = ValidateAndTrim(request);
        if (validationMessage is not null)
        {
            return BadRequest(validationMessage);
        }

        try
        {
            var draft = await drafts.DraftAsync(new AiTextDraftRequest
            {
                Name = request.Name,
                CommonName = request.CommonName,
                ScientificName = request.ScientificName,
                TaxonomicClass = request.Clade
            }, cancellationToken);
            return Ok(new ExtinctAnimalAiTextDraftResponse(
                string.IsNullOrWhiteSpace(request.Profile) ? draft.Profile : null,
                string.IsNullOrWhiteSpace(request.FunFact) ? draft.FunFact : null,
                string.IsNullOrWhiteSpace(request.CommonName) ? draft.CommonName : null,
                string.IsNullOrWhiteSpace(request.ScientificName) ? draft.ScientificName : null,
                draft.Sources,
                draft.NoGoodSources,
                draft.Message,
                draft.Warnings));
        }
        catch (AiDraftException exception)
        {
            return StatusCode(exception.StatusCode, exception.Message);
        }
    }

    private static string? ValidateAndTrim(ExtinctAnimalAiTextDraftRequest request)
    {
        if (new[] { request.Name, request.CommonName, request.ScientificName, request.Clade }
            .Any(value => value?.Any(char.IsControl) == true))
        {
            return "That name has characters we can't use.";
        }

        request.Name = request.Name?.Trim();
        request.CommonName = request.CommonName?.Trim();
        request.ScientificName = request.ScientificName?.Trim();
        request.Clade = request.Clade?.Trim();
        request.Profile = request.Profile?.Trim();
        request.FunFact = request.FunFact?.Trim();

        if (string.IsNullOrWhiteSpace(request.Name) && string.IsNullOrWhiteSpace(request.CommonName) &&
            string.IsNullOrWhiteSpace(request.ScientificName))
        {
            return "Enter an extinct animal name first.";
        }

        return request.Name?.Length > 120 || request.CommonName?.Length > 120 ||
               request.ScientificName?.Length > 150 || request.Clade?.Length > 80
            ? "That name is too long."
            : null;
    }
}
