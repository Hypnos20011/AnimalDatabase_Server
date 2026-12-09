using AnimalDatabase.Api.Models;
using Microsoft.AspNetCore.Mvc;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/form-options")]
public class FormOptionsController : ControllerBase
{
    [HttpGet]
    public IActionResult Get()
    {
        Response.Headers.CacheControl = "public, max-age=3600";
        return Ok(new
        {
            Licenses = LicenseCatalog.Pickable,
            RangeAreas = RangeAreaCatalog.Areas,
            Countries = CountryCatalog.Countries,
            HabitatTypes = HabitatTypeCatalog.Allowed,
            MaxImages = CreateAnimalRequest.MaxImagesPerAnimal,
            MaxHabitatTypes = HabitatTypeCatalog.MaxPerAnimal,
            MaxRangeAreas = RangeAreaCatalog.MaxPerAnimal,
            MaxRangeCountries = CountryCatalog.MaxPerAnimal
        });
    }
}