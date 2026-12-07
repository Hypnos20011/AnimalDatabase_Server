namespace AnimalDatabase.Api.Data;

public sealed class ImageMediaRecord
{
    public int Id { get; set; }
    public string SourceUrl { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? ContentHash { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public string? VariantWidths { get; set; }
    public int? BytesTotal { get; set; }
    public int Attempts { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public string? LastError { get; set; }
    public DateTime UpdatedAt { get; set; }
    public bool ContentHashInUse { get; set; }
}