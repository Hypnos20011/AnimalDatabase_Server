using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services.Media;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/admin/review/dinosaurs")]
[RequireRole(Role.Admin)]
public class DinosaurReviewController : ControllerBase
{
    private readonly IMediaQueue _mediaQueue;
    private readonly IDinosaurRepository _repository;

    public DinosaurReviewController(IDinosaurRepository repository, IMediaQueue mediaQueue)
    {
        _repository = repository;
        _mediaQueue = mediaQueue;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Dinosaur>>> GetPending()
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
        if (result.Status == DinosaurReviewStatus.NotFound)
        {
            return NotFound();
        }

        if (result.Status == DinosaurReviewStatus.NotPending)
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
        if (result.Status == DinosaurReviewStatus.Done)
        {
            _mediaQueue.Notify();
        }

        return result.Status switch
        {
            DinosaurReviewStatus.NotFound => NotFound(),
            DinosaurReviewStatus.NotPending => Conflict(),
            _ => NoContent()
        };
    }
}
