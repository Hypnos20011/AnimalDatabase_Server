namespace AnimalDatabase.Api.Models;

public static class EndemicRangeNormalizer
{
    private static readonly HashSet<string> SmallWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "and", "or", "of", "the", "de", "da", "das", "do", "dos", "del", "la", "le", "du", "von",
        "van", "y", "e", "on", "in", "at", "upon"
    };

    public static string? Normalize(string? rangeRegion)
    {
        if (string.IsNullOrWhiteSpace(rangeRegion))
        {
            return null;
        }

        var words = rangeRegion.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var normalizedWords = new List<string>(words.Length);
        var isFirstWord = true;
        foreach (var word in words)
        {
            var parts = word.Split('-', StringSplitOptions.None);
            for (var index = 0; index < parts.Length; index++)
            {
                parts[index] = NormalizePart(parts[index], isFirstWord);
                isFirstWord = false;
            }

            normalizedWords.Add(string.Join("-", parts));
        }

        return string.Join(" ", normalizedWords);
    }

    public static IReadOnlyList<string> NormalizeDistinctPlaces(IEnumerable<string> places) =>
        places.Select(Normalize)
            .Where(place => !string.IsNullOrEmpty(place))
            .Select(place => place!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(place => place, StringComparer.Ordinal)
            .ToArray();

    private static string NormalizePart(string part, bool isFirstWord)
    {
        if (part.Length == 0)
        {
            return part;
        }

        var letters = part.Where(char.IsLetter).ToArray();
        if (letters.Length >= 2 && letters.All(char.IsUpper))
        {
            return part;
        }

        if (!isFirstWord && SmallWords.Contains(new string(letters)))
        {
            return part.ToLowerInvariant();
        }

        return char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant();
    }
}