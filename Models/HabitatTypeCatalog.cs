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
        "underground"
    });

    public static bool IsAllowed(string? habitatType)
    {
        return habitatType is not null && Allowed.Contains(habitatType, StringComparer.Ordinal);
    }
}