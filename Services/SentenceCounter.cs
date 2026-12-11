namespace AnimalDatabase.Api.Services;

public static class SentenceCounter
{
    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "e.g.", "i.e.", "approx.", "ca.", "sp.", "spp.", "subsp.", "var.", "cf.", "vs.", "St.", "Dr.", "no.", "Mt."
    };

    public static int Count(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var sentences = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character is not ('.' or '!' or '?') ||
                index + 1 < text.Length && !char.IsWhiteSpace(text[index + 1]))
            {
                continue;
            }

            if (character == '.' && (IsDecimalPoint(text, index) || IsAbbreviation(text, index)))
            {
                continue;
            }

            sentences++;
        }

        return sentences;
    }

    private static bool IsDecimalPoint(string text, int index) =>
        index > 0 && index + 1 < text.Length && char.IsDigit(text[index - 1]) && char.IsDigit(text[index + 1]);

    private static bool IsAbbreviation(string text, int index)
    {
        var start = index;
        while (start > 0 && (char.IsLetter(text[start - 1]) || text[start - 1] == '.'))
        {
            start--;
        }

        var abbreviation = text[start..(index + 1)];
        if (Abbreviations.Contains(abbreviation))
        {
            return true;
        }

        return abbreviation.Length == 2 && char.IsUpper(abbreviation[0]) && abbreviation[1] == '.';
    }
}