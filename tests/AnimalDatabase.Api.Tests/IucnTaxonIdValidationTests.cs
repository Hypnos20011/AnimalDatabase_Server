using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class IucnTaxonIdValidationTests
{
    private static List<ValidationResult> Validate(int? taxonId)
    {
        var request = new CreateAnimalRequest
        {
            CommonName = "Okapi",
            Habitat = "Forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            IucnTaxonId = taxonId
        };
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), results, true);
        return results;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public void Null_and_positive_taxon_ids_are_accepted(int? taxonId)
    {
        Assert.Empty(Validate(taxonId));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Non_positive_taxon_ids_are_rejected(int taxonId)
    {
        var error = Assert.Single(Validate(taxonId));
        Assert.Contains(nameof(CreateAnimalRequest.IucnTaxonId), error.MemberNames);
    }

    [Fact]
    public void Taxon_id_uses_the_camel_case_json_property()
    {
        var json = JsonSerializer.Serialize(new CreateAnimalRequest { CommonName = "Okapi", IucnTaxonId = 55014 },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"iucnTaxonId\":55014", json);
    }
}