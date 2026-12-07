namespace AnimalDatabase.Api.Services.Media;

public sealed record ProcessedImage(string ContentHash, int Width, int Height, string VariantWidths, int BytesTotal);