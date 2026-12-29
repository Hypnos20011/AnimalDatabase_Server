using System.Text.RegularExpressions;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using Microsoft.AspNetCore.Mvc;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/admin/range-areas")]
[RequireRole(Role.Admin)]
public sealed class AdminRangeAreasController(IAnimalRepository repository) : ControllerBase
{
    private static readonly Regex SoutheastAsiaHint = new(
        @"(?<![\p{L}\p{N}])(?:southeast\s+asia|south[\s-]+east\s+asia|indomalaya|sundaland|malaysia|malay\s+peninsula|indonesia|borneo|sumatra|java|bali|sulawesi|timor|philippines|myanmar|thailand|laos|cambodia|vietnam|brunei|singapore|komodo)(?![\p{L}\p{N}])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [HttpGet]
    public async Task<ActionResult<AdminRangeAreaReviewResponse>> Get()
    {
        Response.Headers.CacheControl = "no-store";
        var animals = await repository.GetAllAsync(Role.Admin, HttpContext.RequestAborted);
        var legacyOceania = animals
            .Where(animal => animal.RangeAreas.Contains(RangeAreaCatalog.LegacyOceaniaId, StringComparer.Ordinal))
            .OrderBy(animal => animal.CommonName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(animal => animal.Id)
            .Select(ToReviewItem)
            .ToArray();
        var asiaReview = animals
            .Where(animal => animal.RangeAreas.Contains("asia", StringComparer.Ordinal) &&
                             !animal.RangeAreas.Contains("southeast asia", StringComparer.Ordinal))
            .Select(animal => (Animal: animal, MentionsSoutheastAsia: MentionsSoutheastAsianPlace(animal)))
            .OrderByDescending(item => item.MentionsSoutheastAsia)
            .ThenBy(item => item.Animal.CommonName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Animal.Id)
            .Select(item => ToReviewItem(item.Animal) with
            {
                MentionsSoutheastAsia = item.MentionsSoutheastAsia
            })
            .ToArray();

        return Ok(new AdminRangeAreaReviewResponse(legacyOceania, asiaReview));
    }

    private static RangeAreaReviewItem ToReviewItem(Animal animal) => new(
        animal.Id,
        animal.CommonName,
        animal.ScientificName,
        animal.Status,
        animal.RangeAreas.ToArray(),
        animal.RangeRegion,
        animal.RangeKind,
        animal.EndemicTo);

    private static bool MentionsSoutheastAsianPlace(Animal animal)
    {
        return SoutheastAsiaHint.IsMatch(animal.RangeRegion ?? string.Empty) ||
               SoutheastAsiaHint.IsMatch(animal.EndemicTo ?? string.Empty);
    }
}