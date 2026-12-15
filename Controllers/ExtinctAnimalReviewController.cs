using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services.Media;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/extinct/review")]
[RequireRole(Role.Admin)]
public class ExtinctAnimalReviewController : ControllerBase
{
    private readonly IMediaQueue _mediaQueue;
    private readonly IExtinctAnimalRepository _repository;

    public ExtinctAnimalReviewController(IExtinctAnimalRepository repository, IMediaQueue mediaQueue)
    {
        _repository = repository;
        _mediaQueue = mediaQueue;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ExtinctAnimal>>> GetPending()
    {
        var dinosaurs = await _repository.GetPendingAsync();
        return Ok(dinosaurs);
    }

    [HttpPost("{id:int}/approve")]
    public async Task<IActionResult> Approve(int id)
    {
        var dinosaur = await _repository.GetByIdAsync(id, Role.Admin);
        if (dinosaur is null)
        {
            return NotFound();
        }

        if (dinosaur.Status == AnimalStatus.Pending && dinosaur.FossilAreas.Count == 0)
        {
            return BadRequest("Add at least one fossil area before approving.");
        }

        var result = await _repository.ApproveAsync(id);
        if (result.Status == ExtinctAnimalReviewStatus.NotFound)
        {
            return NotFound();
        }

        if (result.Status == ExtinctAnimalReviewStatus.NotPending)
        {
            return Conflict();
        }

        _mediaQueue.Notify();
        return NoContent();
    }

    [HttpPost("{id:int}/reject")]
    public async Task<IActionResult> Reject(
        int id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)]
        RejectAnimalRequest? request)
    {
        var result = await _repository.RejectAsync(id, request?.Note?.Trim());
        if (result.Status == ExtinctAnimalReviewStatus.Done)
        {
            _mediaQueue.Notify();
        }

        return result.Status switch
        {
            ExtinctAnimalReviewStatus.NotFound => NotFound(),
            ExtinctAnimalReviewStatus.NotPending => Conflict(),
            _ => NoContent()
        };
    }
}
