using System.Globalization;

namespace AnimalDatabase.Api.Services;

public static class IucnAssessmentPicker
{
    public static IucnAssessmentData? Pick(IReadOnlyList<IucnAssessmentData> assessments)
    {
        return assessments
            .Where(assessment => assessment.Latest && assessment.ScopeCodes.Contains("1", StringComparer.Ordinal))
            .OrderByDescending(assessment => ParseYear(assessment.YearPublished))
            .ThenByDescending(assessment => assessment.AssessmentDate)
            .FirstOrDefault();
    }

    private static int ParseYear(string? year)
    {
        return int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedYear) ? parsedYear : 0;
    }
}