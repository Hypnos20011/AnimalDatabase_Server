namespace AnimalDatabase.Api.Models;

public static class EndemicRangeNormalizer
{
    public static string? Normalize(string? rangeRegion)
    {
        if (string.IsNullOrWhiteSpace(rangeRegion))
        {
            return null;
        }

        var words = rangeRegion.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" ", words.Select(word =>
            string.Join("-", word.Split('-', StringSplitOptions.None).Select(TitleCasePart))));
    }

    private static string TitleCasePart(string part)
    {
        if (part.Length == 0)
        {
            return part;
        }

        return char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant();
    }
}