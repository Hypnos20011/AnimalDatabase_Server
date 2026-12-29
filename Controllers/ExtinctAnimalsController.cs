using System.ComponentModel.DataAnnotations;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;
using Microsoft.AspNetCore.Mvc;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/extinct")]
public class ExtinctAnimalsController : ControllerBase
{
    private readonly IImageCreditLookup _imageCreditLookup;
    private readonly IMediaQueue _mediaQueue;
    private readonly IExtinctAnimalRepository _repository;

    public ExtinctAnimalsController(IExtinctAnimalRepository repository, IMediaQueue mediaQueue,
        IImageCreditLookup imageCreditLookup)
    {
        _repository = repository;
        _mediaQueue = mediaQueue;
        _imageCreditLookup = imageCreditLookup;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] string? period,
        [FromQuery] string? diet, [FromQuery] string? group,
        [FromQuery, Range(1, int.MaxValue)] int? page = null,
        [FromQuery, Range(1, Pagination.MaxPageSize)] int? pageSize = null)
    {
        if (!ExtinctAnimalPeriodCatalog.TryNormalizeFilter(period, out var normalizedPeriod, out var periodError))
        {
            return BadRequest(periodError);
        }

        if (!ExtinctAnimalDietCatalog.TryNormalizeFilter(diet, out var normalizedDiet, out var dietError))
        {
            return BadRequest(dietError);
        }

        if (!ExtinctAnimalGroupCatalog.TryNormalizeFilter(group, out var normalizedGroup, out var groupError))
        {
            return BadRequest(groupError);
        }

        if (page is null && pageSize is null)
        {
            return Ok(await _repository.GetAllAsync(HttpContext.GetViewerRole(), normalizedPeriod, normalizedDiet,
                normalizedGroup, HttpContext.RequestAborted));
        }

        var dinosaurs = await _repository.GetPageAsync(HttpContext.GetViewerRole(), normalizedPeriod, normalizedDiet,
            normalizedGroup, page ?? Pagination.DefaultPage,
            pageSize ?? Pagination.DefaultPageSize, HttpContext.RequestAborted);
        return Ok(dinosaurs);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ExtinctAnimal>> GetById(int id)
    {
        var dinosaur = await _repository.GetByIdAsync(id, HttpContext.GetViewerRole(), HttpContext.RequestAborted);
        if (dinosaur is null)
        {
            return NotFound();
        }

        return Ok(dinosaur);
    }

    [HttpGet("{id:int}/images")]
    public async Task<ActionResult<IReadOnlyList<ExtinctAnimalImage>>> GetImages(int id)
    {
        var viewer = HttpContext.GetViewerRole();
        if (!await _repository.IsVisibleAsync(id, viewer, HttpContext.RequestAborted))
        {
            return NotFound();
        }

        var images = await _repository.GetImagesByExtinctAnimalIdAsync(id, viewer, HttpContext.RequestAborted);
        return Ok(images);
    }

    [HttpPost]
    [RequireRole(Role.Tester)]
    public async Task<ActionResult<ExtinctAnimal>> Create(CreateExtinctAnimalRequest request)
    {
        var role = (Role)HttpContext.Items[RequireRoleAttribute.RoleItemKey]!;
        if (role == Role.Tester)
        {
            request.FossilAreas = [];
        }

        var factSourceError = ExtinctAnimalFactSourceValidator.ValidateAndNormalize(request);
        if (factSourceError is not null)
        {
            return BadRequest(factSourceError);
        }

        if (role == Role.Admin && request.FossilAreas.Count == 0)
        {
            ModelState.AddModelError(nameof(request.FossilAreas), "Choose at least one fossil area.");
            return ValidationProblem(ModelState);
        }

        if (request.Images.Any(image => image.FocusX is null || image.FocusY is null))
        {
            return BadRequest("Tap the photo to set its focus point.");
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
            if (result.Status == ExtinctAnimalCreateStatus.DuplicateScientificName)
            {
                return Conflict(CreateScientificNameDuplicateMessage(result.Duplicate!, role));
            }

            var dinosaur = result.ExtinctAnimal!;
            _mediaQueue.Notify();
            return CreatedAtAction(nameof(GetById), new { id = dinosaur.Id }, dinosaur);
        }
        catch (ImageCreditLookupException exception)
        {
            return StatusCode(exception.StatusCode, exception.Message);
        }
    }

    [HttpPut("{id:int}")]
    [RequireRole(Role.Tester)]
    public async Task<ActionResult<ExtinctAnimal>> Update(int id, CreateExtinctAnimalRequest request)
    {
        var role = (Role)HttpContext.Items[RequireRoleAttribute.RoleItemKey]!;
        var existingExtinctAnimal = await _repository.GetByIdAsync(id, Role.Admin, HttpContext.RequestAborted);
        if (existingExtinctAnimal is null)
        {
            return NotFound();
        }

        if (role == Role.Tester)
        {
            request.FossilAreas = existingExtinctAnimal.FossilAreas;
        }

        var factSourceError = ExtinctAnimalFactSourceValidator.ValidateAndNormalize(request);
        if (factSourceError is not null)
        {
            return BadRequest(factSourceError);
        }

        var existingImages = await _repository.GetImagesByExtinctAnimalIdAsync(id, Role.Admin,
            HttpContext.RequestAborted);
        if (request.Images.Any(image =>
                AnimalImageIdentity.IsNew(image.Url, existingImages.Select(existing => existing.Url))
                && (image.FocusX is null || image.FocusY is null)))
        {
            return BadRequest("Tap the photo to set its focus point.");
        }

        var duplicate = FindDuplicatePhotos(request.Images.Select(image => (image.Url, (string?)null)));
        if (duplicate is not null)
        {
            return BadRequest(duplicate);
        }

        try
        {
            var images = await _imageCreditLookup.PrepareForSaveAsync(request.Images,
                existingImages.Select(ToStoredAnimalImage).ToArray(), HttpContext.RequestAborted);
            duplicate = FindDuplicatePhotos(images.Select(image => (image.Url, image.OpenverseId)));
            if (duplicate is not null)
            {
                return BadRequest(duplicate);
            }

            var result = await _repository.UpdateAsync(id, request, images, role, HttpContext.RequestAborted);
            if (result.Status == ExtinctAnimalWriteStatus.NotFound)
            {
                return NotFound();
            }

            if (result.Status == ExtinctAnimalWriteStatus.Forbidden)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    "Editing an approved extinct animal needs admin approval.");
            }

            if (result.Status == ExtinctAnimalWriteStatus.PhotosChanged)
            {
                return Conflict("The photos changed while you were editing. Reload and try again.");
            }

            if (result.Status == ExtinctAnimalWriteStatus.DuplicateScientificName)
            {
                return Conflict(CreateScientificNameDuplicateMessage(result.Duplicate!, role));
            }

            _mediaQueue.Notify();
            return Ok(result.ExtinctAnimal);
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
        if (result.Status == ExtinctAnimalDeleteStatus.NotFound)
        {
            return NotFound();
        }

        if (result.Status == ExtinctAnimalDeleteStatus.Forbidden)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        _mediaQueue.Notify();
        return NoContent();
    }

    private static AnimalImage ToStoredAnimalImage(ExtinctAnimalImage image)
    {
        return new AnimalImage
        {
            Id = image.Id,
            AnimalId = image.ExtinctAnimalId,
            Kind = image.Kind,
            Url = image.Url,
            Caption = image.Caption,
            Attribution = image.Attribution,
            SourcePageUrl = image.SourcePageUrl,
            LicenseName = image.LicenseName,
            LicenseUrl = image.LicenseUrl,
            OpenverseId = image.OpenverseId,
            FocusX = image.FocusX,
            FocusY = image.FocusY,
            SortOrder = image.SortOrder,
            CreatedAt = image.CreatedAt
        };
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
            return "An extinct animal with this scientific name already exists.";
        }

        var status = duplicate.Status switch
        {
            AnimalStatus.Pending => ", pending review",
            AnimalStatus.Rejected => ", rejected",
            _ => ""
        };
        return
            $"An extinct animal with this scientific name already exists: {duplicate.CommonName} (id {duplicate.Id}{status}).";
    }
}
