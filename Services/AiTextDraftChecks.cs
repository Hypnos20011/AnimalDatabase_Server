using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Services;

public static class AiTextDraftChecks
{
    private static readonly Regex WordPattern = new(
        @"[\p{L}\p{M}]+(?:['’][\p{L}\p{M}]+)?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Function words are intentionally ignored; repetitions should flag meaningful content words.
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "this", "that", "these", "those", "it", "its", "they", "them", "their", "there",
        "we", "you", "he", "she", "i", "me", "him", "her", "us", "our", "your", "who", "what", "which",
        "and", "or", "but", "nor", "so", "because", "although", "while", "if", "when", "as", "than",
        "of", "to", "in", "on", "at", "by", "for", "from", "with", "into", "over", "under", "between",
        "among", "after", "before", "during", "across", "around", "through", "about", "without", "within",
        "is", "am", "are", "was", "were", "be", "been", "being", "do", "does", "did", "have", "has", "had",
        "can", "could", "may", "might", "must", "shall", "should", "will", "would"
    };

    public static IReadOnlyList<string> GetWarnings(string? profile, string? funFact, params string?[] animalNames)
    {
        var warnings = new List<string>();
        warnings.AddRange(CheckSentenceCounts(profile, funFact));
        warnings.AddRange(CheckNameWords("The profile", profile, animalNames));
        warnings.AddRange(CheckNameWords("Did you know", funFact, animalNames));
        warnings.AddRange(CheckRepeatedContentWords("The profile", profile));
        warnings.AddRange(CheckRepeatedContentWords("Did you know", funFact));
        return warnings;
    }

    public static IReadOnlyList<string> CheckSentenceCounts(string? profile, string? funFact)
    {
        var warnings = new List<string>();
        var profileCount = SentenceCounter.Count(profile);
        if (profileCount != 3)
        {
            var sentenceLabel = profileCount == 1 ? "sentence" : "sentences";
            warnings.Add($"The profile has {profileCount} {sentenceLabel} instead of 3.");
        }

        var funFactCount = SentenceCounter.Count(funFact);
        if (funFactCount != 2)
        {
            var sentenceLabel = funFactCount == 1 ? "sentence" : "sentences";
            warnings.Add($"The Did you know text has {funFactCount} {sentenceLabel} instead of 2.");
        }

        return warnings;
    }

    public static IReadOnlyList<string> CheckNameWords(string label, string? text,
        IEnumerable<string?> animalNames)
    {
        var nameWords = animalNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .SelectMany(name => WordPattern.Matches(name!).Select(match => NormalizeWord(match.Value)))
            .Where(word => word.Length >= 3)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (nameWords.Count == 0 || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var matchedWords = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in WordPattern.Matches(text))
        {
            var word = NormalizeWord(match.Value);
            var nameWord = nameWords.FirstOrDefault(name => MatchesNameWord(word, name));
            if (nameWord is not null && seen.Add(nameWord))
            {
                matchedWords.Add($"{label} uses a name word: {nameWord.ToLowerInvariant()}.");
            }
        }

        return matchedWords;
    }

    public static IReadOnlyList<string> CheckRepeatedContentWords(string label, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var warnings = new List<string>();
        var warnedWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sentence in SentenceCounter.Split(text))
        {
            var seenWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match match in WordPattern.Matches(sentence))
            {
                var word = NormalizeWord(match.Value);
                if (StopWords.Contains(word))
                {
                    continue;
                }

                if (!seenWords.Add(word) && warnedWords.Add(word))
                {
                    warnings.Add($"{label} repeats a content word: {word.ToLowerInvariant()}.");
                }
            }
        }

        return warnings;
    }

    private static bool MatchesNameWord(string word, string nameWord)
    {
        return word.Equals(nameWord, StringComparison.OrdinalIgnoreCase) ||
               word.Equals(nameWord + "s", StringComparison.OrdinalIgnoreCase) ||
               word.Equals(nameWord + "es", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeWord(string word)
    {
        return word.EndsWith("'s", StringComparison.OrdinalIgnoreCase) ||
               word.EndsWith("’s", StringComparison.OrdinalIgnoreCase)
            ? word[..^2]
            : word;
    }
}