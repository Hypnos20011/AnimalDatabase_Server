namespace AnimalDatabase.Api.Models;

public sealed class ImageCredit
{
    public string Url { get; init; } = string.Empty;
    public string? Attribution { get; init; }
    public string? SourcePageUrl { get; init; }
    public string? LicenseName { get; init; }
    public string? LicenseUrl { get; init; }
}
