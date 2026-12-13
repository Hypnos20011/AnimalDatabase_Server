using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

public class HabitatTypeMapperTests
{
    [Fact]
    public void Maps_tiger_habitat_text_in_first_appearance_order()
    {
        var suggested = HabitatTypeMapper.Suggest("rainforests, grasslands, savannas, mangrove swamps");

        Assert.Equal(["tropical rainforest", "grassland", "savanna", "mangroves", "wetland"], suggested);
    }

    [Theory]
    [InlineData("A coral reef", "coral reef")]
    [InlineData("Rocky shores, cliffs, beaches and tide pools", "coast")]
    [InlineData("The river, lake, stream, or pond", "freshwater")]
    [InlineData("Swamps, marshes and bogs", "wetland")]
    [InlineData("Deep seas and deep water", "deep sea")]
    [InlineData("Abyssal and bathyal deep water", "deep sea")]
    [InlineData("City gardens and urban parks", "urban")]
    [InlineData("Shrubs, scrub and heath", "scrubland")]
    [InlineData("Tundras and caves", "tundra", "caves")]
    public void Maps_common_synonyms_and_plural_forms(string text, params string[] expected)
    {
        Assert.Equal(expected, HabitatTypeMapper.Suggest(text));
    }

    [Fact]
    public void Matches_without_case_or_partial_word_sensitivity()
    {
        Assert.Equal(["tropical rainforest", "forest"],
            HabitatTypeMapper.Suggest("RAINFOREST and FORESTS; forestry is not a forest type"));
    }

    [Fact]
    public void Stops_at_five_suggestions_in_appearance_order()
    {
        var suggested = HabitatTypeMapper.Suggest("caves, coast, urban, tundra, scrub, coral reef, ocean");

        Assert.Equal(HabitatTypeCatalog.MaxPerAnimal, suggested.Count);
        Assert.Equal(["caves", "coast", "urban", "tundra", "scrubland"], suggested);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("The species lives across a large region.")]
    [InlineData("The population was recorded on the Galapagos Islands.")]
    [InlineData("The animal was found in a cavernous rock formation.")]
    public void Unmatched_or_geographic_text_returns_no_suggestions(string? text)
    {
        Assert.Empty(HabitatTypeMapper.Suggest(text));
    }

    [Theory]
    [InlineData("Island habitats", "islands")]
    [InlineData("The species inhabits the islands", "islands")]
    public void Island_suggestions_require_habitat_context(string text, string expected)
    {
        Assert.Equal([expected], HabitatTypeMapper.Suggest(text));
    }
}