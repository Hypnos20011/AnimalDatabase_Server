namespace AnimalDatabase.Api.Services;

public sealed record IucnScientificName(string GenusName, string SpeciesName, string? InfraName)
{
    public static bool TryParse(string? value, out IucnScientificName? name)
    {
        name = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var parts = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 3 || parts.Any(part => part.Any(char.IsDigit)
                                                             || part.Contains('×')
                                                             || part.Equals("sp.", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        name = new IucnScientificName(parts[0], parts[1], parts.Length == 3 ? parts[2] : null);
        return true;
    }
}