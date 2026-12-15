using System.Text.RegularExpressions;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public static class ExtinctAnimalNameMatcher
{
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant);

    public static ExtinctAnimalNameCheckResult Match(string scientificName, int? excludeId,
        IReadOnlyList<ExtinctAnimalNameRow> rows, IReadOnlyCollection<string> visibleStatuses)
    {
        var normalized = Normalize(scientificName);
        var genus = Genus(normalized);
        var result = new ExtinctAnimalNameCheckResult { ScientificName = scientificName.Trim() };
        ExtinctAnimalNameRow? exact = null;
        var near = new List<ExtinctAnimalNameRow>();
        foreach (var row in rows)
        {
            if (excludeId is not null && row.Id == excludeId)
            {
                continue;
            }

            var rowScientific = Normalize(row.ScientificName);
            var rowCommon = Normalize(row.CommonName);
            if (rowScientific.Length > 0 && rowScientific == normalized)
            {
                exact ??= row;
                continue;
            }

            var sameGenus = genus.Length >= 4 && Genus(rowScientific) == genus;
            var commonHit = rowCommon.Length > 0 && rowCommon == normalized;
            var contained = rowScientific.Length > 0 &&
                            (rowScientific.StartsWith(normalized + " ", StringComparison.Ordinal) ||
                             normalized.StartsWith(rowScientific + " ", StringComparison.Ordinal));
            if (sameGenus || commonHit || contained)
            {
                near.Add(row);
            }
        }

        if (exact is not null)
        {
            result.Blocked = true;
            if (visibleStatuses.Contains(exact.Status))
            {
                result.Exact = ToMatch(exact);
                var status = exact.Status switch
                {
                    AnimalStatus.Pending => ", pending review",
                    AnimalStatus.Rejected => ", rejected",
                    _ => ""
                };
                result.Message =
                    $"An extinct animal with this scientific name already exists: {exact.CommonName} (id {exact.Id}{status}).";
            }
            else
            {
                result.Message = "An extinct animal with this scientific name already exists.";
            }
        }

        result.NearMatches = near
            .Where(row => visibleStatuses.Contains(row.Status))
            .OrderBy(row => row.CommonName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Id)
            .Take(8)
            .Select(ToMatch)
            .ToList();
        return result;
    }

    private static ExtinctAnimalNameMatch ToMatch(ExtinctAnimalNameRow row)
    {
        return new ExtinctAnimalNameMatch
        {
            Id = row.Id,
            CommonName = row.CommonName,
            ScientificName = row.ScientificName,
            Status = row.Status
        };
    }

    private static string Normalize(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? "" : Whitespace.Replace(value.Trim(), " ").ToLowerInvariant();
    }

    private static string Genus(string normalized)
    {
        var space = normalized.IndexOf(' ');
        return space < 0 ? normalized : normalized[..space];
    }
}
