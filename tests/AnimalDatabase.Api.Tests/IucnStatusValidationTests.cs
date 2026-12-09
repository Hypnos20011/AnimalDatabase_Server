using System.ComponentModel.DataAnnotations;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class IucnStatusValidationTests
{
    private static List<ValidationResult> Validate(string? status)
    {
        var request = new CreateAnimalRequest
        {
            CommonName = "Okapi",
            Habitat = "Forest",
            HabitatTypes = ["forest"],
            RangeRegion = "Africa",
            IucnStatus = status
        };
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), results, true);
        return results;
    }

    [Theory]
    [InlineData("least concern")]
    [InlineData("near threatened")]
    [InlineData("vulnerable")]
    [InlineData("endangered")]
    [InlineData("critically endangered")]
    [InlineData("extinct in the wild")]
    [InlineData("extinct")]
    [InlineData("data deficient")]
    [InlineData("not evaluated")]
    public void Every_listed_iucn_status_is_accepted(string status)
    {
        Assert.Empty(Validate(status));
    }

    [Fact]
    public void An_animal_without_an_iucn_status_is_accepted()
    {
        Assert.Empty(Validate(null));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("Not Evaluated")]
    [InlineData("not_evaluated")]
    [InlineData("NE")]
    [InlineData("")]
    public void Anything_outside_the_list_is_rejected(string status)
    {
        var error = Assert.Single(Validate(status));
        Assert.Contains(nameof(CreateAnimalRequest.IucnStatus), error.MemberNames);
    }
}