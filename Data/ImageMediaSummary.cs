namespace AnimalDatabase.Api.Data;

public sealed class ImageMediaSummary
{
    public int Pending { get; set; }
    public int Ready { get; set; }
    public int Failed { get; set; }
    public long TotalBytes { get; set; }
    public IReadOnlyList<ImageMediaFailure> Failures { get; set; } = [];
}

public sealed class ImageMediaFailure
{
    public string SourceUrl { get; set; } = string.Empty;
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public IReadOnlyList<int> AnimalIds { get; set; } = [];
}