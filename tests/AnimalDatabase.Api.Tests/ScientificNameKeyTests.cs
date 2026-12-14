using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

public class ScientificNameKeyTests
{
    [Theory]
    [InlineData("HOMO sapiens", "homo sapiens")]
    [InlineData("Árvíz_tűrő", "arviz turo")]
    [InlineData("Panthera_tigris (Linnaeus, 1758) subspecies", "panthera tigris")]
    [InlineData("Panthera (author (year)) leo", "panthera leo")]
    [InlineData("  Canis   lupus familiaris Smith ", "canis lupus")]
    [InlineData("Pica pica", "pica pica")]
    [InlineData("Homo", null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Creates_normalized_two_word_key(string? scientificName, string? expected)
    {
        Assert.Equal(expected, ScientificNameKey.Create(scientificName));
    }
}