using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class EndemicRangeNormalizerTests
{
    [Theory]
    [InlineData("south africa, lesotho and eswatini", "South Africa, Lesotho and Eswatini")]
    [InlineData("isle of man", "Isle of Man")]
    [InlineData("democratic republic of the congo", "Democratic Republic of the Congo")]
    [InlineData("buru and the sula islands", "Buru and the Sula Islands")]
    [InlineData("the hajar mountains", "The Hajar Mountains")]
    [InlineData("são tomé", "São Tomé")]
    [InlineData("timor-leste", "Timor-Leste")]
    [InlineData("pacific-antarctic ridge", "Pacific-Antarctic Ridge")]
    [InlineData("usa", "Usa")]
    [InlineData("USA", "USA")]
    [InlineData("LORD HOWE ISLAND", "LORD HOWE ISLAND")]
    [InlineData("country of, origin", "Country of, Origin")]
    [InlineData("north-and-south", "North-and-South")]
    [InlineData("côte d'ivoire", "Côte D'ivoire")]
    [InlineData("  south   africa,   lesotho and eswatini  ", "South Africa, Lesotho and Eswatini")]
    public void Normalize_applies_endemic_place_casing(string value, string expected)
    {
        Assert.Equal(expected, EndemicRangeNormalizer.Normalize(value));
    }

    [Theory]
    [InlineData("or")]
    [InlineData("of")]
    [InlineData("de")]
    [InlineData("da")]
    [InlineData("das")]
    [InlineData("do")]
    [InlineData("dos")]
    [InlineData("del")]
    [InlineData("la")]
    [InlineData("le")]
    [InlineData("du")]
    [InlineData("von")]
    [InlineData("van")]
    [InlineData("y")]
    [InlineData("e")]
    [InlineData("on")]
    [InlineData("in")]
    [InlineData("at")]
    [InlineData("upon")]
    public void Normalize_lowercases_each_noninitial_small_word(string smallWord)
    {
        Assert.Equal($"Place {smallWord} Coast", EndemicRangeNormalizer.Normalize($"place {smallWord} coast"));
    }

    [Fact]
    public void Normalize_distinct_places_normalizes_before_deduplicating_and_sorting()
    {
        var places = EndemicRangeNormalizer.NormalizeDistinctPlaces(
        [
            "South Africa, Lesotho And Eswatini", "south africa, lesotho and eswatini",
            "Buru And The Sula Islands", "Buru and the Sula Islands"
        ]);

        Assert.Equal(["Buru and the Sula Islands", "South Africa, Lesotho and Eswatini"], places);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Normalize_returns_null_for_empty_values(string? value)
    {
        Assert.Null(EndemicRangeNormalizer.Normalize(value));
    }
}