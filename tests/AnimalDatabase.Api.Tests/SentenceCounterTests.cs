using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

public class SentenceCounterTests
{
    [Fact]
    public void Count_ignores_initials_decimals_and_common_abbreviations()
    {
        Assert.Equal(3,
            SentenceCounter.Count("The lion (P. leo) lives in Africa. It weighs 3.5 kg e.g. when young. It hunts at night."));
    }

    [Theory]
    [InlineData("The animal is small. It lives in a forest! It hunts at night?", 3)]
    [InlineData("A. B. Smith studies the lion. It is nocturnal.", 2)]
    [InlineData("The animal is ca. 3 m long. It lives near Mt. Kenya.", 2)]
    [InlineData("", 0)]
    [InlineData("No sentence ending", 0)]
    public void Count_handles_sentence_endings(string text, int expected)
    {
        Assert.Equal(expected, SentenceCounter.Count(text));
    }
}