using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Data;

public static class ScientificNameDuplicateMatcher
{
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