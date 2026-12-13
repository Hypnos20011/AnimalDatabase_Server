namespace AnimalDatabase.Api.Models;

public static class HabitatTypeCatalog
{
    public const int MaxPerAnimal = 5;

    public static IReadOnlyList<string> Allowed { get; } = Array.AsReadOnly(new[]
    {
        "forest",
        "tropical rainforest",
        "grassland",
        "savanna",
        "desert",
        "mountains",
        "wetland",
        "freshwater",
        "ocean",
        "deep sea",
        "underground",
        "coral reef",
        "coast",
        "mangroves",
        "caves",
        "islands",
        "scrubland",
        "tundra",
        "urban"
    });

    public static bool IsAllowed(string? habitatType)
    {
        return habitatType is not null && Allowed.Contains(habitatType, StringComparer.Ordinal);
    }
}