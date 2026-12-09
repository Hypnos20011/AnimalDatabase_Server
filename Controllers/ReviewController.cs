using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services.Media;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/admin/review/animals")]
[RequireRole(Role.Admin)]
public class ReviewController : ControllerBase
{
    private readonly IMediaQueue _mediaQueue;
    private readonly IAnimalRepository _repository;

    public ReviewController(IAnimalRepository repository, IMediaQueue mediaQueue)
    {
        _repository = repository;
        _mediaQueue = mediaQueue;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Animal>>> GetPending()
    {
        var animals = await _repository.GetPendingAsync();
        return Ok(animals);
    }

    [HttpPost("{id:int}/approve")]
    public async Task<IActionResult> Approve(int id)
    {
        var result = await _repository.ApproveAsync(id);
        if (result.Status == AnimalReviewStatus.NotFound)
        {
            return NotFound();
        }

        if (result.Status == AnimalReviewStatus.NotPending)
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
        if (result.Status == AnimalReviewStatus.Done)
        {
            _mediaQueue.Notify();
        }

        return result.Status switch
        {
            AnimalReviewStatus.NotFound => NotFound(),
            AnimalReviewStatus.NotPending => Conflict(),
            _ => NoContent()
        };
    }
}