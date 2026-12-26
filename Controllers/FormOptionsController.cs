using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using Microsoft.AspNetCore.Mvc;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/form-options")]
public class FormOptionsController : ControllerBase
{
    private readonly IAnimalRepository _repository;

    public FormOptionsController(IAnimalRepository repository)
    {
        _repository = repository;
    }

    [HttpGet]
    public IActionResult Get()
    {
        Response.Headers.CacheControl = "public, max-age=3600";
        return Ok(new
        {
            Licenses = LicenseCatalog.Pickable,
            RangeAreas = RangeAreaCatalog.Areas,
            HabitatTypes = HabitatTypeCatalog.Allowed,
            MaxImages = CreateAnimalRequest.MaxImagesPerAnimal,
            MaxHabitatTypes = HabitatTypeCatalog.MaxPerAnimal,
            MaxRangeAreas = RangeAreaCatalog.MaxPerAnimal
        });
    }

    [HttpGet("endemic-places")]
    [RequireRole(Role.Admin)]
    public async Task<ActionResult<IReadOnlyList<string>>> GetEndemicPlaces()
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await _repository.GetEndemicPlacesAsync(HttpContext.RequestAborted));
    }
}