using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Services;

public static class ScientificNameKey
{
    private static readonly Regex ParentheticalText = new(@"\([^()]*\)", RegexOptions.Compiled);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    public static string? Create(string? scientificName)
    {
        if (string.IsNullOrWhiteSpace(scientificName))
        {
            return null;
        }

        var normalized = scientificName.Replace('_', ' ');
        string previous;
        do
        {
            previous = normalized;
            normalized = ParentheticalText.Replace(normalized, " ");
        } while (!normalized.Equals(previous, StringComparison.Ordinal));

        normalized = Whitespace.Replace(normalized.Trim(), " ");
        var words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2)
        {
            return null;
        }

        var firstTwoWords = $"{words[0]} {words[1]}".ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var key = new StringBuilder(firstTwoWords.Length);
        foreach (var rune in firstTwoWords.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category is not UnicodeCategory.NonSpacingMark and not UnicodeCategory.SpacingCombiningMark and
                not UnicodeCategory.EnclosingMark)
            {
                key.Append(rune.ToString());
            }
        }

        return key.ToString();
    }
}