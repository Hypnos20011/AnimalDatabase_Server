namespace AnimalDatabase.Api.Data;

public sealed record RangeDatasetCountry(string CountryName, string? CountryCode);

public sealed record RangeDatasetMatch(
    string DatasetKey,
    string DisplayName,
    string? SourceUrl,
    string? LicenceName,
    string? LicenceUrl,
    string? Citation,
    bool NonCommercialOnly,
    IReadOnlyList<RangeDatasetCountry> Countries);