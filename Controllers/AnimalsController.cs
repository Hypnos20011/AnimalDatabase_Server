using System.ComponentModel.DataAnnotations;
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
    private readonly IIucnStatusService _iucnStatusService;
    private readonly IMediaQueue _mediaQueue;
    private readonly IAnimalRepository _repository;

    public AnimalsController(IAnimalRepository repository, IMediaQueue mediaQueue, IImageCreditLookup imageCreditLookup,
        IIucnRefreshQueue iucnRefreshQueue, IIucnStatusService iucnStatusService)
    {
        _repository = repository;
        _mediaQueue = mediaQueue;
        _imageCreditLookup = imageCreditLookup;
        _iucnRefreshQueue = iucnRefreshQueue;
        _iucnStatusService = iucnStatusService;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery, Range(1, int.MaxValue)] int? page = null,
        [FromQuery, Range(1, Pagination.MaxPageSize)] int? pageSize = null)
    {
        if (page is null && pageSize is null)
        {
            return Ok(await _repository.GetAllAsync(HttpContext.GetViewerRole(), HttpContext.RequestAborted));
        }

        var animals = await _repository.GetPageAsync(HttpContext.GetViewerRole(), page ?? Pagination.DefaultPage,
            pageSize ?? Pagination.DefaultPageSize, HttpContext.RequestAborted);
        return Ok(animals);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<Animal>> GetById(int id)
    {
        var animal = await _repository.GetByIdAsync(id, HttpContext.GetViewerRole(), HttpContext.RequestAborted);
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
        if (!await _repository.IsVisibleAsync(id, viewer, HttpContext.RequestAborted))
        {
            return NotFound();
        }

        var images = await _repository.GetImagesByAnimalIdAsync(id, viewer, HttpContext.RequestAborted);
        return Ok(images);
    }

    [HttpPost]
    [RequireRole(Role.Tester)]
    public async Task<ActionResult<Animal>> Create(CreateAnimalRequest request)
    {
        var role = (Role)HttpContext.Items[RequireRoleAttribute.RoleItemKey]!;
        if (role == Role.Admin && request.RangeAreas.Contains(RangeAreaCatalog.LegacyOceaniaId,
                StringComparer.Ordinal))
        {
            ModelState.AddModelError(nameof(request.RangeAreas), "Oceania is no longer a selectable range area.");
            return ValidationProblem(ModelState);
        }

        var factSourceError = await FactSourceValidator.ValidateAndNormalizeAsync(request,
            HttpContext.RequestServices.GetRequiredService<ITraitDatasetStore>(), HttpContext.RequestAborted);
        if (factSourceError is not null)
        {
            return BadRequest(factSourceError);
        }

        var rangeKindError = request.ApplyRangeKind(isCreate: true);
        if (rangeKindError is not null)
        {
            ModelState.AddModelError(nameof(request.RangeRegion), rangeKindError);
            return ValidationProblem(ModelState);
        }

        if (role == Role.Admin && request.RangeAreas.Count == 0)
        {
            ModelState.AddModelError(nameof(request.RangeAreas),
                "Choose at least one continent or ocean, or Worldwide.");
            return ValidationProblem(ModelState);
        }

        if (request.Images.Any(image => image.FocusX is null || image.FocusY is null))
        {
            return BadRequest("Tap the photo to set its focus point.");
        }

        if (role == Role.Tester)
        {
            request.RangeAreas = [];
            request.DangerLevel = null;
            request.ActivityPattern = null;
            request.Skittishness = null;
            request.HandlingOk = null;
        }

        var duplicate = FindDuplicatePhotos(request.Images.Select(image => (image.Url, (string?)null)));
        if (duplicate is not null)
        {
            return BadRequest(duplicate);
        }

        try
        {
            var images = await _imageCreditLookup.PrepareForSaveAsync(request.Images, [], HttpContext.RequestAborted);
            duplicate = FindDuplicatePhotos(images.Select(image => (image.Url, image.OpenverseId)));
            if (duplicate is not null)
            {
                return BadRequest(duplicate);
            }

            var result = await _repository.CreateAsync(request, images, role, HttpContext.RequestAborted);
            if (result.Status == AnimalCreateStatus.DuplicateScientificName)
            {
                return Conflict(CreateScientificNameDuplicateMessage(result.Duplicate!, role));
            }

            var animal = result.Animal!;
            _mediaQueue.Notify();
            var refreshedAnimal = await RefreshAndReloadAsync(animal);
            return CreatedAtAction(nameof(GetById), new { id = animal.Id }, refreshedAnimal);
        }
        catch (ImageCreditLookupException exception)
        {
            return StatusCode(exception.StatusCode, exception.Message);
        }
    }

    [HttpPut("{id:int}")]
    [RequireRole(Role.Tester)]
    public async Task<ActionResult<Animal>> Update(int id, CreateAnimalRequest request)
    {
        var role = (Role)HttpContext.Items[RequireRoleAttribute.RoleItemKey]!;
        var factSourceError = await FactSourceValidator.ValidateAndNormalizeAsync(request,
            HttpContext.RequestServices.GetRequiredService<ITraitDatasetStore>(), HttpContext.RequestAborted);
        if (factSourceError is not null)
        {
            return BadRequest(factSourceError);
        }

        var existingAnimal = await _repository.GetByIdAsync(id, Role.Admin, HttpContext.RequestAborted);
        if (existingAnimal is null)
        {
            return NotFound();
        }

        var rangeKindError = request.ApplyRangeKind(existingAnimal.RangeKind);
        if (rangeKindError is not null)
        {
            ModelState.AddModelError(nameof(request.RangeRegion), rangeKindError);
            return ValidationProblem(ModelState);
        }

        var existingImages = await _repository.GetImagesByAnimalIdAsync(id, Role.Admin, HttpContext.RequestAborted);
        if (request.Images.Any(image =>
                AnimalImageIdentity.IsNew(image.Url, existingImages.Select(existing => existing.Url))
                && (image.FocusX is null || image.FocusY is null)))
        {
            return BadRequest("Tap the photo to set its focus point.");
        }

        if (role == Role.Tester)
        {
            request.RangeAreas = existingAnimal.RangeAreas;
            request.DangerLevel = existingAnimal.DangerLevel;
            request.ActivityPattern = existingAnimal.ActivityPattern;
            request.Skittishness = existingAnimal.Skittishness;
            request.HandlingOk = existingAnimal.HandlingOk;
        }

        if (role == Role.Admin && request.RangeAreas.Contains(RangeAreaCatalog.LegacyOceaniaId,
                StringComparer.Ordinal) &&
            !existingAnimal.RangeAreas.Contains(RangeAreaCatalog.LegacyOceaniaId, StringComparer.Ordinal))
        {
            ModelState.AddModelError(nameof(request.RangeAreas), "Oceania can only be kept on an existing animal.");
            return ValidationProblem(ModelState);
        }

        var duplicate = FindDuplicatePhotos(request.Images.Select(image => (image.Url, (string?)null)));
        if (duplicate is not null)
        {
            return BadRequest(duplicate);
        }

        try
        {
            var images = await _imageCreditLookup.PrepareForSaveAsync(request.Images, existingImages,
                HttpContext.RequestAborted);
            duplicate = FindDuplicatePhotos(images.Select(image => (image.Url, image.OpenverseId)));
            if (duplicate is not null)
            {
                return BadRequest(duplicate);
            }

            var result = await _repository.UpdateAsync(id, request, images, role, HttpContext.RequestAborted);
            if (result.Status == AnimalWriteStatus.NotFound)
            {
                return NotFound();
            }

            if (result.Status == AnimalWriteStatus.Forbidden)
            {
                return StatusCode(StatusCodes.Status403Forbidden, "Editing an approved animal needs admin approval.");
            }

            if (result.Status == AnimalWriteStatus.PhotosChanged)
            {
                return Conflict("The photos changed while you were editing. Reload and try again.");
            }

            if (result.Status == AnimalWriteStatus.DuplicateScientificName)
            {
                return Conflict(CreateScientificNameDuplicateMessage(result.Duplicate!, role));
            }

            _mediaQueue.Notify();
            var refreshedAnimal = await RefreshAndReloadAsync(result.Animal!);
            return Ok(refreshedAnimal);
        }
        catch (ImageCreditLookupException exception)
        {
            return StatusCode(exception.StatusCode, exception.Message);
        }
    }

    [HttpDelete("{id:int}")]
    [RequireRole(Role.Tester)]
    public async Task<IActionResult> Delete(int id)
    {
        var role = (Role)HttpContext.Items[RequireRoleAttribute.RoleItemKey]!;
        var result = await _repository.DeleteAsync(id, role == Role.Tester, HttpContext.RequestAborted);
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

    private async Task<Animal> RefreshAndReloadAsync(Animal animal)
    {
        if (_iucnStatusService.TokenConfigured)
        {
            await _iucnStatusService.RefreshAnimalAsync(animal.Id, false, HttpContext.RequestAborted);
        }
        else
        {
            _iucnRefreshQueue.Enqueue(animal.Id);
        }

        return await _repository.GetByIdAsync(animal.Id, Role.Admin, HttpContext.RequestAborted) ?? animal;
    }

    private static string? FindDuplicatePhotos(IEnumerable<(string Url, string? OpenverseId)> images)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var position = 0;
        foreach (var (url, openverseId) in images)
        {
            position++;
            foreach (var key in AnimalImageIdentity.Keys(url, openverseId))
            {
                if (seen.TryGetValue(key, out var firstPosition))
                {
                    return $"Photos {firstPosition} and {position} are the same photo. Remove one of them.";
                }

                seen.TryAdd(key, position);
            }
        }

        return null;
    }

    private static string CreateScientificNameDuplicateMessage(ScientificNameDuplicate duplicate, Role role)
    {
        if (role == Role.Tester && !AnimalVisibility.StatusesFor(role).Contains(duplicate.Status))
        {
            return "An animal with this scientific name already exists.";
        }

        var status = duplicate.Status switch
        {
            AnimalStatus.Pending => ", pending review",
            AnimalStatus.Rejected => ", rejected",
            _ => ""
        };
        return
            $"An animal with this scientific name already exists: {duplicate.CommonName} (id {duplicate.Id}{status}).";
    }
}