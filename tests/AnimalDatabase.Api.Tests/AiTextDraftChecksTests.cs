using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

public class AiTextDraftChecksTests
{
    [Fact]
    public void Correct_three_and_two_sentence_text_has_no_warnings()
    {
        var warnings = AiTextDraftChecks.GetWarnings(
            "This animal moves quietly. It bonds with family. Young animals play together.",
            "A parent guards offspring. A group reunites later.",
            "Okapi", "Okapia johnstoni");

        Assert.Empty(warnings);
    }

    [Fact]
    public void Incorrect_sentence_counts_warn_for_each_text()
    {
        var warnings = AiTextDraftChecks.CheckSentenceCounts("One sentence. Two sentences.", "One sentence.");

        Assert.Equal(
            [
                "The profile has 2 sentences instead of 3.",
                "The Did you know text has 1 sentence instead of 2."
            ],
            warnings);
    }

    [Fact]
    public void Sentence_count_does_not_split_abbreviations_or_decimal_numbers()
    {
        var warnings = AiTextDraftChecks.CheckSentenceCounts(
            "A measure of 3.5 units appears, e.g. in these examples. An event dates to c. 1700. A third sentence.",
            "One event occurs. Another follows.");

        Assert.Empty(warnings);
    }

    [Theory]
    [InlineData("A petrel returns.")]
    [InlineData("Several PETRELS return.")]
    [InlineData("The petrel's route shifts.")]
    [InlineData("The petrel’s route shifts.")]
    public void Name_words_plurals_and_possessives_are_warned(string text)
    {
        var warnings = AiTextDraftChecks.CheckNameWords("Did you know", text, ["Desertas petrel"]);

        Assert.Equal(["Did you know uses a name word: petrel."], warnings);
    }

    [Fact]
    public void Name_parts_shorter_than_three_letters_are_ignored()
    {
        var warnings = AiTextDraftChecks.CheckNameWords("profile", "A li bird returns.", ["Li"]);

        Assert.Empty(warnings);
    }

    [Fact]
    public void A_name_part_inside_another_word_is_not_a_match()
    {
        var warnings = AiTextDraftChecks.CheckNameWords("profile", "A petrel returns.", ["pet"]);

        Assert.Empty(warnings);
    }

    [Fact]
    public void Repeated_content_words_warn_but_repeated_stop_words_do_not()
    {
        var warnings = AiTextDraftChecks.CheckRepeatedContentWords("The profile", "The bird follows the bird.");

        Assert.Equal(["The profile repeats a content word: bird."], warnings);
    }

    [Fact]
    public void Repeated_function_words_alone_do_not_warn()
    {
        var warnings = AiTextDraftChecks.CheckRepeatedContentWords("The profile", "The, the, and the.");

        Assert.Empty(warnings);
    }
}