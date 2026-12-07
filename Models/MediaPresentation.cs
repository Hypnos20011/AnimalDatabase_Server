namespace AnimalDatabase.Api.Models;

public sealed class MediaPresentation
{
    public string Src { get; init; } = string.Empty;
    public string Srcset { get; init; } = string.Empty;
    public int Width { get; init; }
    public int Height { get; init; }
}