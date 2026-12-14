using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class RangeCountryCatalogTests
{
    [Fact]
    public void Catalog_contains_the_249_unique_iso_alpha2_countries_and_territories()
    {
        Assert.Equal(249, RangeCountryCatalog.Countries.Count);
        Assert.Equal(249, RangeCountryCatalog.Countries.Select(country => country.Code)
            .Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(249, RangeCountryCatalog.Countries.Select(country => country.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(RangeCountryCatalog.Countries, country =>
        {
            Assert.Equal(2, country.Code.Length);
            Assert.Contains(country.Continent,
                new[] { "africa", "antarctica", "asia", "europe", "north america", "oceania", "south america" });
        });
    }

    [Theory]
    [InlineData("Cote d'Ivoire", "CI", "Côte d'Ivoire")]
    [InlineData("Ivory Coast", "CI", "Côte d'Ivoire")]
    [InlineData("  CÔTE D'IVOIRE ", "CI", "Côte d'Ivoire")]
    [InlineData("United States of America", "US", "United States")]
    [InlineData("UK", "GB", "United Kingdom")]
    [InlineData("Türkiye", "TR", "Turkey")]
    public void Names_and_aliases_normalize_to_one_catalog_entry(string input, string expectedCode,
        string expectedName)
    {
        Assert.True(RangeCountryCatalog.TryGetByName(input, out var country));
        Assert.Equal(expectedCode, country.Code);
        Assert.Equal(expectedName, country.Name);
    }

    [Theory]
    [InlineData("AQ", "antarctica")]
    [InlineData("BV", "antarctica")]
    [InlineData("GS", "antarctica")]
    [InlineData("HM", "antarctica")]
    [InlineData("TF", "antarctica")]
    [InlineData("FJ", "oceania")]
    [InlineData("RU", "europe")]
    [InlineData("TR", "asia")]
    [InlineData("KZ", "asia")]
    [InlineData("EG", "africa")]
    [InlineData("GL", "north america")]
    [InlineData("BB", "north america")]
    [InlineData("BQ", "north america")]
    public void Countries_are_assigned_to_the_required_continent(string code, string continent)
    {
        Assert.True(RangeCountryCatalog.TryGetByCode(code, out var country));
        Assert.Equal(continent, country.Continent);
    }

    [Fact]
    public void Invalid_codes_fall_back_to_the_country_name_and_three_letter_codes_are_rejected()
    {
        Assert.True(RangeCountryCatalog.TryResolve("XX", "New Zealand", out var country));
        Assert.Equal("NZ", country.Code);
        Assert.False(RangeCountryCatalog.TryGetByCode("USA", out _));
    }
}