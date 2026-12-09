using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;
using Microsoft.AspNetCore.Mvc;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/animals")]
public class AnimalsController : ControllerBase
{
    private readonly IImageCreditLookup _imageCreditLookup;
    private readonly IIucnRefreshQueue _iucnRefreshQueue;
    private readonly IMediaQueue _mediaQueue;
    private readonly IAnimalRepository _repository;

    public AnimalsController(IAnimalRepository repository, IMediaQueue mediaQueue, IImageCreditLookup imageCreditLookup,
        IIucnRefreshQueue iucnRefreshQueue)
    {
        _repository = repository;
        _mediaQueue = mediaQueue;
        _imageCreditLookup = imageCreditLookup;
        _iucnRefreshQueue = iucnRefreshQueue;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Animal>>> GetAll()
    {
        var animals = await _repository.GetAllAsync(HttpContext.GetViewerRole());
        return Ok(animals);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<Animal>> GetById(int id)
    {
        var animal = await _repository.GetByIdAsync(id, HttpContext.GetViewerRole());
        if (animal is null)
        {
            return NotFound();
        }

        return Ok(animal);
    }

    [HttpGet("{id:int}/images")]
    public async Task<ActionResult<IReadOnlyList<AnimalImage>>> GetImages(int id)
    {
        var viewer = HttpContext.GetViewerRole();
        if (!await _repository.IsVisibleAsync(id, viewer))
        {
            return NotFound();
        }

        var images = await _repository.GetImagesByAnimalIdAsync(id, viewer);
        return Ok(images);
    }

    [HttpPost]
    [RequireRole(Role.Tester)]
    public async Task<ActionResult<Animal>> Create(CreateAnimalRequest request)
    {
        try
        {
            await _imageCreditLookup.PrepareForSaveAsync(request.Images, HttpContext.RequestAborted);
        }
        catch (ImageCreditLookupException exception)
        {
            return StatusCode(exception.StatusCode, exception.Message);
        }

        var role = (Role)HttpContext.Items[RequireRoleAttribute.RoleItemKey]!;
        var animal = await _repository.CreateAsync(request, role);
        _iucnRefreshQueue.Enqueue(animal.Id);
        _mediaQueue.Notify();
        return CreatedAtAction(nameof(GetById), new { id = animal.Id }, animal);
    }

    [HttpPut("{id:int}")]
    [RequireRole(Role.Tester)]
    public async Task<ActionResult<Animal>> Update(int id, CreateAnimalRequest request)
    {
        try
        {
            await _imageCreditLookup.PrepareForSaveAsync(request.Images, HttpContext.RequestAborted);
        }
        catch (ImageCreditLookupException exception)
        {
            return StatusCode(exception.StatusCode, exception.Message);
        }

        var role = (Role)HttpContext.Items[RequireRoleAttribute.RoleItemKey]!;
        var result = await _repository.UpdateAsync(id, request, role);
        if (result.Status == AnimalWriteStatus.NotFound)
        {
            return NotFound();
        }

        if (result.Status == AnimalWriteStatus.Forbidden)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "Editing an approved animal needs admin approval.");
        }

        _iucnRefreshQueue.Enqueue(id);
        _mediaQueue.Notify();
        return Ok(result.Animal);
    }

    [HttpDelete("{id:int}")]
    [RequireRole(Role.Tester)]
    public async Task<IActionResult> Delete(int id)
    {
        var role = (Role)HttpContext.Items[RequireRoleAttribute.RoleItemKey]!;
        var result = await _repository.DeleteAsync(id, role == Role.Tester);
        if (result.Status == AnimalDeleteStatus.NotFound)
        {
            return NotFound();
        }

        if (result.Status == AnimalDeleteStatus.Forbidden)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        _mediaQueue.Notify();
        return NoContent();
    }
}