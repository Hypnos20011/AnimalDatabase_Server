using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class ScientificNameDuplicateMatcherTests
{
    [Theory]
    [InlineData("Duplicate entry 'panthera leo' for key 'uq_animals_scientific_name_normalized'", 1062, true)]
    [InlineData("Duplicate entry 'panthera leo' for key 'animals.uq_animals_scientific_name_normalized'", 1062, true)]
    [InlineData("Duplicate entry 'panthera leo' for key `uq_animals_scientific_name_normalized`", 1062, true)]
    [InlineData("Duplicate entry 'panthera leo' for key `animals`.`uq_animals_scientific_name_normalized`", 1062, true)]
    [InlineData("Duplicate entry 'panthera leo' for key 'uq_animals_scientific_name_normalized_other'", 1062, false)]
    [InlineData("Duplicate entry 'panthera leo' for key 'uq_animals_scientific_name_normalized'", 1064, false)]
    [InlineData("A different database error", 1062, false)]
    public void Named_index_conflict_detection_only_matches_the_requested_duplicate_key(string errorMessage,
        int errorNumber, bool expected)
    {
        Assert.Equal(expected, ScientificNameDuplicateMatcher.IsNamedUniqueIndexViolation(errorNumber, errorMessage,
            "uq_animals_scientific_name_normalized"));
    }
    [Fact]
    public void Find_trims_and_ignores_case_without_collapsing_spaces_or_accents()
    {
        var matches = new[]
        {
            new ScientificNameDuplicate(1, "Cafe", "Café animal", AnimalStatus.Approved),
            new ScientificNameDuplicate(2, "Lion", "Panthera leo", AnimalStatus.Approved),
            new ScientificNameDuplicate(3, "Lion", "Panthera  leo", AnimalStatus.Approved)
        };

        Assert.Equal(2, ScientificNameDuplicateMatcher.Find("  PANTHERA LEO ", matches)?.Id);
        Assert.Equal(3, ScientificNameDuplicateMatcher.Find("Panthera  leo", matches)?.Id);
        Assert.Null(ScientificNameDuplicateMatcher.Find("Cafe animal", matches));
    }

    [Fact]
    public void Find_prefers_the_lowest_id_approved_match_then_the_lowest_id_other_match()
    {
        var matches = new[]
        {
            new ScientificNameDuplicate(9, "Pending", "Same name", AnimalStatus.Pending),
            new ScientificNameDuplicate(5, "Rejected", "Same name", AnimalStatus.Rejected),
            new ScientificNameDuplicate(8, "Approved 8", "Same name", AnimalStatus.Approved),
            new ScientificNameDuplicate(3, "Approved 3", "Same name", AnimalStatus.Approved)
        };

        Assert.Equal(3, ScientificNameDuplicateMatcher.Find("Same name", matches)?.Id);
        Assert.Equal(5, ScientificNameDuplicateMatcher.Find("Same name", matches.Where(match =>
            match.Status != AnimalStatus.Approved))?.Id);
    }

    [Fact]
    public void Find_excludes_the_current_animal_and_ignores_empty_names()
    {
        var matches = new[]
        {
            new ScientificNameDuplicate(10, "Self", "Same name", AnimalStatus.Approved),
            new ScientificNameDuplicate(11, "Other", "Same name", AnimalStatus.Pending),
            new ScientificNameDuplicate(12, "Blank", "   ", AnimalStatus.Approved)
        };

        Assert.Equal(11, ScientificNameDuplicateMatcher.Find("Same name", matches, 10)?.Id);
        Assert.Null(ScientificNameDuplicateMatcher.Find("   ", matches));
        Assert.Null(ScientificNameDuplicateMatcher.Find(null, matches));
    }
}