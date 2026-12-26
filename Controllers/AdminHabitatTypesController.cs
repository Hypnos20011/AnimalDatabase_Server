using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/admin/habitat-types/review")]
[RequireRole(Role.Admin)]
public sealed class AdminHabitatTypesController : ControllerBase
{
    private readonly IHabitatTypeReviewRepository _repository;

    public AdminHabitatTypesController(IHabitatTypeReviewRepository repository)
    {
        _repository = repository;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<HabitatTypeReviewItem>>> Get()
    {
        var animals = await _repository.GetHabitatReviewAnimalsAsync(HttpContext.RequestAborted);
        var items = new List<HabitatTypeReviewItem>();
        foreach (var animal in animals)
        {
            var remainingSlots = HabitatTypeCatalog.MaxPerAnimal - animal.HabitatTypes.Count;
            if (remainingSlots <= 0)
            {
                continue;
            }

            var existingTypes = animal.HabitatTypes.ToHashSet(StringComparer.Ordinal);
            var suggestedNewTypes = HabitatTypeMapper.Suggest(animal.Habitat)
                .Where(habitatType => !existingTypes.Contains(habitatType))
                .Take(remainingSlots)
                .ToList();
            if (suggestedNewTypes.Count == 0)
            {
                continue;
            }

            items.Add(new HabitatTypeReviewItem
            {
                Id = animal.Id,
                CommonName = animal.CommonName,
                ScientificName = animal.ScientificName,
                Habitat = animal.Habitat,
                CurrentHabitatTypes = animal.HabitatTypes.ToList(),
                SuggestedNewTypes = suggestedNewTypes
            });
        }

        return Ok(items);
    }

    [HttpPost("{id:int}")]
    public async Task<ActionResult<HabitatTypeReviewUpdate>> Add(int id,
        [FromBody] AddHabitatTypesRequest? request)
    {
        var habitatTypes = request?.HabitatTypes;
        if (habitatTypes is null || habitatTypes.Count == 0)
        {
            return BadRequest("Choose at least one habitat type to add.");
        }

        if (habitatTypes.Any(habitatType => !HabitatTypeCatalog.IsAllowed(habitatType)))
        {
            return BadRequest("Each habitat type must exactly match one of the catalog values.");
        }

        if (habitatTypes.Distinct(StringComparer.Ordinal).Count() != habitatTypes.Count)
        {
            return BadRequest("Habitat types must not contain duplicates.");
        }

        var result = await _repository.AppendHabitatTypesAsync(id, habitatTypes, HttpContext.RequestAborted);
        return result.Status switch
        {
            HabitatTypeAppendStatus.Added => Ok(new HabitatTypeReviewUpdate
            {
                Id = id,
                HabitatTypes = result.HabitatTypes.ToList()
            }),
            HabitatTypeAppendStatus.NotFound => NotFound(),
            HabitatTypeAppendStatus.Conflict => Conflict(new
            {
                message = result.Message,
                habitatTypes = result.HabitatTypes
            }),
            _ => throw new ArgumentOutOfRangeException(nameof(result.Status))
        };
    }
}