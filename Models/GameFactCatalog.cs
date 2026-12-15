namespace AnimalDatabase.Api.Models;

public static class GameFactCatalog
{
    public static IReadOnlyList<string> DangerLevels { get; } = Array.AsReadOnly(new[]
    {
        "Harmless", "Mild", "Venomous", "Dangerous"
    });

    public static IReadOnlyList<string> ActivityPatterns { get; } = Array.AsReadOnly(new[]
    {
        "Diurnal", "Nocturnal", "Crepuscular", "Cathemeral"
    });

    public static IReadOnlyList<string> SkittishnessLevels { get; } = Array.AsReadOnly(new[]
    {
        "Low", "Medium", "High"
    });

    public static bool IsDangerLevelAllowed(string? value)
    {
        return DangerLevels.Contains(value, StringComparer.Ordinal);
    }

    public static bool IsActivityPatternAllowed(string? value)
    {
        return ActivityPatterns.Contains(value, StringComparer.Ordinal);
    }

    public static bool IsSkittishnessAllowed(string? value)
    {
        return SkittishnessLevels.Contains(value, StringComparer.Ordinal);
    }
}