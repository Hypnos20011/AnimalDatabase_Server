using System.ComponentModel.DataAnnotations;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

public class ExtinctAnimalValidationTests
{
    [Fact]
    public void Null_sizes_and_wingspan_are_accepted()
    {
        Assert.Empty(Validate());
    }

    [Fact]
    public void Minimum_above_maximum_is_rejected()
    {
        var error = Assert.Single(Validate(request =>
        {
            request.LengthMmMin = 100m;
            request.LengthMmMax = 50m;
        }));
        Assert.Equal(nameof(CreateExtinctAnimalRequest.LengthMmMin), Assert.Single(error.MemberNames));
        Assert.Contains("minimum can't be larger than the maximum", error.ErrorMessage);
    }

    [Fact]
    public void Lived_minimum_above_maximum_is_rejected()
    {
        var error = Assert.Single(Validate(request =>
        {
            request.LivedMyaMin = 80m;
            request.LivedMyaMax = 66m;
        }));
        Assert.Equal(nameof(CreateExtinctAnimalRequest.LivedMyaMin), Assert.Single(error.MemberNames));
    }

    [Fact]
    public void Unknown_period_is_rejected()
    {
        var error = Assert.Single(Validate(request => request.Period = "Cenozoic"));
        Assert.Contains(nameof(CreateExtinctAnimalRequest.Period), error.MemberNames);
    }

    [Fact]
    public void Period_and_diet_are_normalized()
    {
        var request = Valid();
        request.Period = " jurassic ";
        request.Diet = "Herbivore";
        request.Locomotion = "QUADRUPEDAL";
        Assert.Empty(Validate(request));
        Assert.Equal("Jurassic", request.Period);
        Assert.Equal("herbivore", request.Diet);
        Assert.Equal("quadrupedal", request.Locomotion);
    }

    [Fact]
    public void Unknown_fact_cannot_also_have_a_value()
    {
        var error = Assert.Single(Validate(request =>
        {
            request.UnknownFacts = ["weight"];
            request.WeightGramsMin = 1m;
        }));
        Assert.Contains("can't have both a value and Unknown", error.ErrorMessage);
    }

    [Fact]
    public void Hyphenated_fossil_area_is_rejected()
    {
        var error = Assert.Single(Validate(request => request.FossilAreas = ["north-america"]));
        Assert.Contains("valid range area id", error.ErrorMessage);
    }

    [Fact]
    public void Spaced_fossil_area_id_is_accepted()
    {
        Assert.Empty(Validate(request => request.FossilAreas = ["north america"]));
    }

    [Fact]
    public void Http_source_url_is_rejected()
    {
        var error = Assert.Single(Validate(request => request.SourceUrl = "http://en.wikipedia.org/wiki/Tyrannosaurus"));
        Assert.Contains(nameof(CreateExtinctAnimalRequest.SourceUrl), error.MemberNames);
    }

    [Fact]
    public void Fact_source_requires_a_value_and_a_dinosaur_source_kind()
    {
        var missingValue = ExtinctAnimalFactSourceValidator.ValidateAndNormalize(Valid(request =>
        {
            request.FactSources =
            [
                new AnimalFactSource { Fact = "wingspan", SourceKind = "wikipedia" }
            ];
        }));
        Assert.Equal("A fact source cannot be provided when that fact has no value.", missingValue);

        var dataset = ExtinctAnimalFactSourceValidator.ValidateAndNormalize(Valid(request =>
        {
            request.LengthMmMax = 1000m;
            request.FactSources =
            [
                new AnimalFactSource { Fact = "length", SourceKind = "dataset", DatasetKey = "combine" }
            ];
        }));
        Assert.Equal("A fact source sourceKind must be wikipedia, manual, ai, or paleobiodb.", dataset);
    }

    private static List<ValidationResult> Validate(Action<CreateExtinctAnimalRequest>? mutate = null)
    {
        return Validate(Valid(mutate));
    }

    private static List<ValidationResult> Validate(CreateExtinctAnimalRequest request)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), results, true);
        return results;
    }

    private static CreateExtinctAnimalRequest Valid(Action<CreateExtinctAnimalRequest>? mutate = null)
    {
        var request = new CreateExtinctAnimalRequest
        {
            CommonName = "Tyrannosaurus rex",
            ScientificName = "Tyrannosaurus rex",
            Group = "dinosaur",
            Period = "Cretaceous",
            Diet = "carnivore",
            Locomotion = "bipedal",
            FossilRegion = "western North America",
            FossilAreas = ["north america"],
            UnknownFacts = [],
            Images = []
        };
        mutate?.Invoke(request);
        return request;
    }
}
