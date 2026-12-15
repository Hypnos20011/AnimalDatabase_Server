namespace AnimalDatabase.Api.Services;

public static class SentenceCounter
{
    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "e.g.", "i.e.", "approx.", "ca.", "c.", "sp.", "spp.", "subsp.", "var.", "cf.", "vs.", "St.", "Dr.", "no.",
        "Mt."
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
                (index + 1 < text.Length && !char.IsWhiteSpace(text[index + 1])))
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

    public static IReadOnlyList<string> Split(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var sentences = new List<string>();
        var sentenceStart = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character is not ('.' or '!' or '?') || !IsSentenceEnd(text, index))
            {
                continue;
            }

            if (character == '.' && (IsDecimalPoint(text, index) || IsAbbreviation(text, index)))
            {
                continue;
            }

            AddSentence(sentences, text[sentenceStart..(index + 1)]);
            sentenceStart = index + 1;
        }

        AddSentence(sentences, text[sentenceStart..]);
        return sentences;
    }

    private static void AddSentence(ICollection<string> sentences, string text)
    {
        var sentence = text.Trim();
        if (sentence.Length > 0)
        {
            sentences.Add(sentence);
        }
    }

    private static bool IsSentenceEnd(string text, int index)
    {
        var next = index + 1;
        while (next < text.Length && text[next] is '\'' or '"' or '\u2019' or '\u201d' or ')' or ']' or '}')
        {
            next++;
        }

        return next == text.Length || char.IsWhiteSpace(text[next]);
    }

    private static bool IsDecimalPoint(string text, int index)
    {
        return index > 0 && index + 1 < text.Length && char.IsDigit(text[index - 1]) && char.IsDigit(text[index + 1]);
    }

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