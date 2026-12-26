using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Data;

public static class ScientificNameDuplicateMatcher
{
    public static bool IsNamedUniqueIndexViolation(int errorNumber, string errorMessage, string indexName)
    {
        if (errorNumber != 1062)
        {
            return false;
        }

        var keyMarker = errorMessage.LastIndexOf("for key", StringComparison.OrdinalIgnoreCase);
        if (keyMarker < 0)
        {
            return false;
        }

        var keyName = errorMessage[(keyMarker + "for key".Length)..].Trim().Trim('\'', '"', '`');
        var finalName = keyName.Split('.').Last().Trim().Trim('\'', '"', '`');
        return string.Equals(finalName, indexName, StringComparison.OrdinalIgnoreCase);
    }

    public static ScientificNameDuplicate? Find(string? scientificName, IEnumerable<ScientificNameDuplicate> matches,
        int? excludedAnimalId = null)
    {
        if (string.IsNullOrWhiteSpace(scientificName))
        {
            return null;
        }

        var trimmedName = scientificName.Trim();
        return matches
            .Where(match => match.Id != excludedAnimalId && !string.IsNullOrWhiteSpace(match.ScientificName) &&
                            string.Equals(match.ScientificName.Trim(), trimmedName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(match => match.Status == AnimalStatus.Approved ? 0 : 1)
            .ThenBy(match => match.Id)
            .FirstOrDefault();
    }
}