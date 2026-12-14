using System.ComponentModel.DataAnnotations;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class GameFieldsValidationTests
{
    [Fact]
    public void Allowed_game_fact_values_and_empty_optional_values_validate()
    {
        var request = ValidRequest();
        foreach (var value in GameFactCatalog.DangerLevels)
        {
            request.DangerLevel = value;
            Assert.Empty(Validate(request));
        }

        foreach (var value in GameFactCatalog.ActivityPatterns)
        {
            request.ActivityPattern = value;
            Assert.Empty(Validate(request));
        }

        foreach (var value in GameFactCatalog.SkittishnessLevels)
        {
            request.Skittishness = value;
            Assert.Empty(Validate(request));
        }

        foreach (var value in new string?[] { null, "", "  " })
        {
            request.DangerLevel = value;
            request.ActivityPattern = value;
            request.Skittishness = value;

            Assert.Null(request.DangerLevel);
            Assert.Null(request.ActivityPattern);
            Assert.Null(request.Skittishness);
            Assert.Empty(Validate(request));
        }

        request.HandlingOk = true;
        Assert.Empty(Validate(request));
        request.HandlingOk = false;
        Assert.Empty(Validate(request));
        request.HandlingOk = null;
        Assert.Empty(Validate(request));
    }

    [Fact]
    public void Invalid_game_fact_values_name_the_field_and_allowed_values()
    {
        var invalidValues = new (string Field, Action<CreateAnimalRequest> Set, string ExpectedValue)[]
        {
            (nameof(CreateAnimalRequest.DangerLevel), request => request.DangerLevel = "harmless", "Harmless"),
            (nameof(CreateAnimalRequest.DangerLevel), request => request.DangerLevel = "Mild (painful bite or sting)",
                "Harmless"),
            (nameof(CreateAnimalRequest.DangerLevel), request => request.DangerLevel = "unknown", "Harmless"),
            (nameof(CreateAnimalRequest.DangerLevel), request => request.DangerLevel = "NE", "Harmless"),
            (nameof(CreateAnimalRequest.ActivityPattern), request => request.ActivityPattern = "crepuscular",
                "Crepuscular"),
            (nameof(CreateAnimalRequest.ActivityPattern), request => request.ActivityPattern = "nocturnal",
                "Nocturnal"),
            (nameof(CreateAnimalRequest.ActivityPattern), request => request.ActivityPattern = "unknown", "Diurnal"),
            (nameof(CreateAnimalRequest.Skittishness), request => request.Skittishness = "medium", "Medium"),
            (nameof(CreateAnimalRequest.Skittishness), request => request.Skittishness = "low", "Low"),
            (nameof(CreateAnimalRequest.Skittishness), request => request.Skittishness = "unknown", "High")
        };

        foreach (var (field, setValue, expectedValue) in invalidValues)
        {
            var request = ValidRequest();
            setValue(request);
            var error = Assert.Single(Validate(request), result => result.MemberNames.Contains(field));
            Assert.Contains(expectedValue, error.ErrorMessage);
        }
    }

    [Theory]
    [InlineData("FoundIn")]
    [InlineData("found_in")]
    [InlineData("endemic")]
    [InlineData("EndemicTo")]
    [InlineData("native to")]
    public void Invalid_range_kind_is_rejected_with_the_supported_tokens(string rangeKind)
    {
        var request = ValidRequest();
        request.RangeKind = rangeKind;

        var error = Assert.Single(Validate(request), result =>
            result.MemberNames.Contains(nameof(CreateAnimalRequest.RangeKind)));

        Assert.Contains(RangeKindCatalog.FoundIn, error.ErrorMessage);
        Assert.Contains(RangeKindCatalog.EndemicTo, error.ErrorMessage);
    }

    [Theory]
    [InlineData(RangeKindCatalog.FoundIn)]
    [InlineData(RangeKindCatalog.EndemicTo)]
    public void Supported_range_kinds_are_accepted(string rangeKind)
    {
        var request = ValidRequest();
        request.RangeKind = rangeKind;

        Assert.Empty(Validate(request));
    }

    [Theory]
    [InlineData("  lord   HOWE-island ", "Lord HOWE-Island")]
    [InlineData("lord howe island", "Lord Howe Island")]
    [InlineData("north  AMERICA", "North AMERICA")]
    [InlineData("new-york--city", "New-York--City")]
    [InlineData("são tomé", "São Tomé")]
    [InlineData("SÃO TOMÉ", "SÃO TOMÉ")]
    [InlineData("timor-leste", "Timor-Leste")]
    [InlineData("côte d'ivoire", "Côte D'ivoire")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" \t\r\n ", null)]
    public void Endemic_range_normalization_is_culture_independent_and_preserves_hyphens(string? input,
        string? expected)
    {
        Assert.Equal(expected, EndemicRangeNormalizer.Normalize(input));
    }

    [Fact]
    public void Endemic_range_validation_normalizes_and_enforces_the_normalized_length()
    {
        var exactly120Characters = ValidRequest();
        exactly120Characters.RangeKind = RangeKindCatalog.EndemicTo;
        exactly120Characters.RangeRegion = new string('a', 120);

        Assert.Empty(Validate(exactly120Characters));
        Assert.Equal(new string('A', 1) + new string('a', 119), exactly120Characters.RangeRegion);

        var tooLong = ValidRequest();
        tooLong.RangeKind = RangeKindCatalog.EndemicTo;
        tooLong.RangeRegion = new string('a', 121);
        var lengthError = Assert.Single(Validate(tooLong), result =>
            result.MemberNames.Contains(nameof(CreateAnimalRequest.RangeRegion)));
        Assert.Contains("120 characters", lengthError.ErrorMessage);

        var missing = ValidRequest();
        missing.RangeKind = RangeKindCatalog.EndemicTo;
        missing.RangeRegion = "  ";
        var missingError = Assert.Single(Validate(missing), result =>
            result.MemberNames.Contains(nameof(CreateAnimalRequest.RangeRegion)));
        Assert.Contains("endemic to", missingError.ErrorMessage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Missing_range_kind_defaults_on_create_and_preserves_the_stored_kind_on_update(string? rangeKind)
    {
        var create = ValidRequest();
        create.RangeKind = rangeKind;
        Assert.Null(create.ApplyRangeKind(isCreate: true));
        Assert.Equal(RangeKindCatalog.FoundIn, create.RangeKind);

        var update = ValidRequest();
        update.RangeKind = rangeKind;
        Assert.Null(update.ApplyRangeKind(RangeKindCatalog.EndemicTo));
        Assert.Equal(RangeKindCatalog.EndemicTo, update.RangeKind);

        var foundIn = ValidRequest();
        foundIn.RangeKind = rangeKind;
        Assert.Null(foundIn.ApplyRangeKind(RangeKindCatalog.FoundIn));
        Assert.Equal(RangeKindCatalog.FoundIn, foundIn.RangeKind);

        var previouslyUnset = ValidRequest();
        previouslyUnset.RangeKind = rangeKind;
        Assert.Null(previouslyUnset.ApplyRangeKind());
        Assert.Equal(RangeKindCatalog.FoundIn, previouslyUnset.RangeKind);
    }

    [Fact]
    public void Found_in_range_text_is_not_normalized_and_200_characters_are_accepted()
    {
        const string rangeRegion = "Western coasts of Central and South America, including the Galápagos Islands";
        var request = ValidRequest();
        request.RangeKind = RangeKindCatalog.FoundIn;
        request.RangeRegion = rangeRegion;

        Assert.Empty(Validate(request));
        Assert.Equal(rangeRegion, request.RangeRegion);

        request.RangeRegion = new string('a', 200);
        Assert.Empty(Validate(request));
    }

    [Theory]
    [InlineData(null, "Range / region is required.")]
    [InlineData(RangeKindCatalog.FoundIn, "Range / region is required.")]
    [InlineData(RangeKindCatalog.EndemicTo, "Range / region is required when the range kind is endemic to.")]
    public void Blank_range_has_the_error_for_its_kind(string? rangeKind, string expectedMessage)
    {
        var request = ValidRequest();
        request.RangeKind = rangeKind;
        request.RangeRegion = "  ";
        var error = Assert.Single(Validate(request), result =>
            result.MemberNames.Contains(nameof(CreateAnimalRequest.RangeRegion)));

        Assert.Equal(expectedMessage, error.ErrorMessage);
    }

    private static CreateAnimalRequest ValidRequest() => new()
    {
        CommonName = "Test animal",
        IucnStatus = IucnStatusCatalog.LeastConcern,
        HabitatTypes = ["forest"],
        RangeAreas = ["africa"],
        RangeRegion = "Africa"
    };

    private static IReadOnlyList<ValidationResult> Validate(CreateAnimalRequest request)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), results, true);
        return results;
    }
}