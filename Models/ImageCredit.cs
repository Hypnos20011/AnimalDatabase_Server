namespace AnimalDatabase.Api.Models;

public sealed class ImageCredit
{
    public string Url { get; init; } = string.Empty;
    public string? Attribution { get; init; }
    public string? SourcePageUrl { get; init; }
    public string? LicenseName { get; init; }
    public string? LicenseUrl { get; init; }
    public string? LicenseId { get; init; }
    public string? OpenverseId { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public UsedOnAnimal? UsedOnAnimal { get; set; }
}

public sealed record UsedOnAnimal(int Id, string CommonName);