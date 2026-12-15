using System.ComponentModel.DataAnnotations;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class IucnStatusValidationTests
{
    private static CreateAnimalRequest Request(string? status) => new()
    {
        CommonName = "Okapi",
        Habitat = "Forest",
        HabitatTypes = ["forest"],
        RangeRegion = "Africa",
        IucnStatus = status
    };

    private static List<ValidationResult> Validate(string? status)
    {
        var request = Request(status);
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), results, true);
        return results;
    }

    [Fact]
    public void Iucn_status_catalog_exposes_and_accepts_allowed_statuses()
    {
        Assert.Contains(IucnStatusCatalog.LeastConcern, IucnStatusCatalog.Allowed);
        Assert.True(IucnStatusCatalog.IsAllowed(IucnStatusCatalog.LeastConcern));
        Assert.False(IucnStatusCatalog.IsAllowed("unknown"));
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

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_iucn_status_is_rejected_with_the_required_message(string? status)
    {
        var error = Assert.Single(Validate(status));

        Assert.Equal("IUCN status is required.", error.ErrorMessage);
        Assert.Contains(nameof(CreateAnimalRequest.IucnStatus), error.MemberNames);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("Unknown")]
    [InlineData("a made-up status")]
    [InlineData("not_evaluated")]
    [InlineData("NE")]
    public void Anything_outside_the_list_is_rejected(string status)
    {
        var error = Assert.Single(Validate(status));

        Assert.Contains(nameof(CreateAnimalRequest.IucnStatus), error.MemberNames);
        Assert.Contains("IUCN status must be one of:", error.ErrorMessage);
    }

    [Theory]
    [InlineData("  Least Concern  ", "least concern")]
    [InlineData("Near Threatened", "near threatened")]
    [InlineData("NOT EVALUATED", "not evaluated")]
    public void Valid_iucn_status_is_trimmed_and_stored_lowercase(string status, string expected)
    {
        var request = Request(status);

        Assert.Empty(Validate(request.IucnStatus));
        Assert.Equal(expected, request.IucnStatus);
    }
}