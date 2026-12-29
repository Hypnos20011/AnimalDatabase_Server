using System.ComponentModel.DataAnnotations;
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
    public async Task<IActionResult> GetPending(
        [FromQuery, Range(1, int.MaxValue)] int? page = null,
        [FromQuery, Range(1, Pagination.MaxPageSize)] int? pageSize = null)
    {
        if (page is null && pageSize is null)
        {
            return Ok(await _repository.GetPendingAsync(HttpContext.RequestAborted));
        }

        var animals = await _repository.GetPendingPageAsync(page ?? Pagination.DefaultPage,
            pageSize ?? Pagination.DefaultPageSize, HttpContext.RequestAborted);
        return Ok(animals);
    }

    [HttpPost("{id:int}/approve")]
    public async Task<IActionResult> Approve(int id)
    {
        var animal = await _repository.GetByIdAsync(id, Role.Admin, HttpContext.RequestAborted);
        if (animal is null)
        {
            return NotFound();
        }

        if (animal.Status == AnimalStatus.Pending && animal.RangeAreas.Count == 0)
        {
            return BadRequest("Add at least one range area under Game facts before approving.");
        }

        var result = await _repository.ApproveAsync(id, HttpContext.RequestAborted);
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
        var result = await _repository.RejectAsync(id, request?.Note?.Trim(), HttpContext.RequestAborted);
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