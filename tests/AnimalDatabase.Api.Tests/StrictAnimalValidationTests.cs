using System.ComponentModel.DataAnnotations;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class StrictAnimalValidationTests
{
    [Fact]
    public void Missing_habitat_types_are_rejected_with_the_expected_message()
    {
        var request = ValidRequest();
        request.HabitatTypes = [];

        AssertValidationMessage(request, "Choose at least one habitat type.", nameof(CreateAnimalRequest.HabitatTypes));
    }

    [Fact]
    public void Blank_habitat_is_rejected_with_the_expected_message()
    {
        var request = ValidRequest();
        request.Habitat = " ";

        AssertValidationMessage(request, "Habitat is required.", nameof(CreateAnimalRequest.Habitat));
    }

    [Fact]
    public void Blank_range_text_is_rejected_with_the_expected_message()
    {
        var request = ValidRequest();
        request.RangeRegion = " ";

        AssertValidationMessage(request, "Range / region is required.", nameof(CreateAnimalRequest.RangeRegion));
    }

    [Theory]
    [InlineData("Africa")]
    [InlineData("unknown-area")]
    public void Unknown_range_area_ids_are_rejected(string area)
    {
        var request = ValidRequest();
        request.RangeAreas = [area];

        AssertValidationMessage(request, "Each range area must be a valid range area id.",
            nameof(CreateAnimalRequest.RangeAreas));
    }

    [Fact]
    public void Duplicate_range_areas_are_rejected()
    {
        var request = ValidRequest();
        request.RangeAreas = ["africa", "africa"];

        AssertValidationMessage(request, "Range areas must not contain duplicates.", nameof(CreateAnimalRequest.RangeAreas));
    }

    [Fact]
    public void Worldwide_cannot_be_combined_with_other_areas()
    {
        var request = ValidRequest();
        request.RangeAreas = ["worldwide", "africa"];

        AssertValidationMessage(request, "Worldwide can't be combined with other areas.",
            nameof(CreateAnimalRequest.RangeAreas));
    }

    [Fact]
    public void More_than_twelve_range_areas_are_rejected()
    {
        var request = ValidRequest();
        request.RangeAreas = RangeAreaCatalog.Areas.Take(13).Select(area => area.Id).ToList();

        Assert.Contains(Validate(request), result =>
            result.ErrorMessage == "No more than 12 range areas are allowed."
            && result.MemberNames.Contains(nameof(CreateAnimalRequest.RangeAreas)));
    }

    [Theory]
    [InlineData("at")]
    [InlineData("ZZ")]
    public void Invalid_country_codes_are_rejected(string code)
    {
        var request = ValidRequest();
        request.RangeCountries = [code];

        AssertValidationMessage(request, "Each country must be a valid ISO country code.",
            nameof(CreateAnimalRequest.RangeCountries));
    }

    [Fact]
    public void Duplicate_country_codes_are_rejected()
    {
        var request = ValidRequest();
        request.RangeCountries = ["AT", "AT"];

        AssertValidationMessage(request, "Range countries must not contain duplicates.",
            nameof(CreateAnimalRequest.RangeCountries));
    }

    [Fact]
    public void More_than_fifty_country_codes_are_rejected()
    {
        var request = ValidRequest();
        request.RangeCountries = CountryCatalog.Countries.Take(51).Select(country => country.Code).ToList();

        AssertValidationMessage(request, "No more than 50 range countries are allowed.",
            nameof(CreateAnimalRequest.RangeCountries));
    }

    [Fact]
    public void A_valid_range_with_no_countries_is_accepted()
    {
        var request = ValidRequest();

        Assert.Empty(Validate(request));
    }

    [Fact]
    public void Null_range_lists_are_rejected()
    {
        var request = ValidRequest();
        request.RangeAreas = null!;
        request.RangeCountries = null!;

        var results = Validate(request);

        Assert.Contains(results, result => result.ErrorMessage == "Range areas must be provided as an array.");
        Assert.Contains(results, result => result.ErrorMessage == "Range countries must be provided as an array.");
    }

    [Fact]
    public void Unknown_measurement_fact_without_a_value_is_valid()
    {
        var request = ValidRequest();
        request.UnknownFacts = ["weight"];

        Assert.Empty(Validate(request));
    }

    [Fact]
    public void Unknown_measurement_fact_with_a_value_is_rejected_with_its_label()
    {
        var request = ValidRequest();
        request.UnknownFacts = ["weight"];
        request.WeightGramsMin = 1;

        AssertValidationMessage(request, "Weight can't have both a value and Unknown.",
            nameof(CreateAnimalRequest.UnknownFacts));
    }

    [Fact]
    public void Invalid_unknown_fact_keys_and_duplicates_are_rejected()
    {
        var invalidKey = ValidRequest();
        invalidKey.UnknownFacts = ["Weight"];
        AssertValidationMessage(invalidKey, "Each unknown fact must be a valid fact key.",
            nameof(CreateAnimalRequest.UnknownFacts));

        var duplicate = ValidRequest();
        duplicate.UnknownFacts = ["weight", "weight"];
        AssertValidationMessage(duplicate, "Unknown facts must not contain duplicates.",
            nameof(CreateAnimalRequest.UnknownFacts));
    }

    private static CreateAnimalRequest ValidRequest() => new()
    {
        CommonName = "Example animal",
        Habitat = "Forest",
        HabitatTypes = ["forest"],
        RangeRegion = "Africa",
        RangeAreas = ["africa"]
    };

    private static List<ValidationResult> Validate(CreateAnimalRequest request)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), results, true);
        return results;
    }

    private static void AssertValidationMessage(CreateAnimalRequest request, string message, string memberName)
    {
        var result = Assert.Single(Validate(request));
        Assert.Equal(message, result.ErrorMessage);
        Assert.Contains(memberName, result.MemberNames);
    }
}