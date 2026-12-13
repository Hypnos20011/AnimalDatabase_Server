using System.ComponentModel.DataAnnotations;
using AnimalDatabase.Api.Models;
using Xunit;

namespace AnimalDatabase.Api.Tests;

public class HabitatTypeValidationTests
{
    public static IEnumerable<object[]> AllowedHabitatTypes =>
        HabitatTypeCatalog.Allowed.Select(habitatType => new object[] { habitatType });

    private static List<ValidationResult> Validate(List<string>? habitatTypes = null, string? habitat = "Forest")
    {
        var request = new CreateAnimalRequest
        {
            CommonName = "Okapi",
            Habitat = habitat,
            HabitatTypes = habitatTypes ?? new(),
            RangeRegion = "Africa",
            IucnStatus = IucnStatusCatalog.LeastConcern,
            RangeAreas = ["africa"]
        };
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), results, true);
        return results;
    }

    [Theory]
    [MemberData(nameof(AllowedHabitatTypes))]
    public void Every_listed_habitat_type_is_accepted(string habitatType)
    {
        Assert.Empty(Validate([habitatType]));
    }

    [Fact]
    public void Several_different_habitat_types_are_accepted()
    {
        Assert.Empty(Validate(["ocean", "freshwater"]));
    }

    [Theory]
    [InlineData("coral reef")]
    [InlineData("coast")]
    [InlineData("mangroves")]
    [InlineData("caves")]
    [InlineData("islands")]
    [InlineData("scrubland")]
    [InlineData("tundra")]
    [InlineData("urban")]
    public void New_habitat_types_are_accepted(string habitatType)
    {
        Assert.Empty(Validate([habitatType]));
    }

    [Fact]
    public void An_empty_habitat_type_list_is_rejected()
    {
        var error = Assert.Single(Validate([]));
        Assert.Contains(nameof(CreateAnimalRequest.HabitatTypes), error.MemberNames);
    }

    [Fact]
    public void Habitat_text_is_optional_when_habitat_types_are_selected()
    {
        Assert.Empty(Validate(["forest"], habitat: null));
    }

    [Fact]
    public void Five_habitat_types_are_accepted()
    {
        Assert.Empty(Validate(HabitatTypeCatalog.Allowed.Take(HabitatTypeCatalog.MaxPerAnimal).ToList()));
    }

    [Fact]
    public void More_than_five_habitat_types_are_rejected_once()
    {
        var error = Assert.Single(Validate(HabitatTypeCatalog.Allowed.Take(HabitatTypeCatalog.MaxPerAnimal + 1).ToList()));
        Assert.Contains(nameof(CreateAnimalRequest.HabitatTypes), error.MemberNames);
    }

    [Fact]
    public void Duplicate_habitat_types_are_rejected_once()
    {
        var error = Assert.Single(Validate(["forest", "forest"]));
        Assert.Contains(nameof(CreateAnimalRequest.HabitatTypes), error.MemberNames);
    }

    [Fact]
    public void Null_habitat_type_entry_is_rejected_once()
    {
        var error = Assert.Single(Validate([null!]));
        Assert.Contains(nameof(CreateAnimalRequest.HabitatTypes), error.MemberNames);
    }

    [Theory]
    [InlineData("banana")]
    [InlineData("Forest")]
    [InlineData("rainforest")]
    [InlineData("Savanna")]
    [InlineData("savannah")]
    [InlineData("")]
    public void Anything_outside_the_list_is_rejected(string habitatType)
    {
        var error = Assert.Single(Validate([habitatType]));
        Assert.Contains(nameof(CreateAnimalRequest.HabitatTypes), error.MemberNames);
    }
}