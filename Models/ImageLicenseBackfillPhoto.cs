namespace AnimalDatabase.Api.Models;

public sealed class ImageLicenseBackfillPhoto
{
    public int Id { get; set; }
    public string Url { get; set; } = string.Empty;
    public string? Attribution { get; set; }
    public string? LicenseName { get; set; }
    public string? LicenseUrl { get; set; }
}
