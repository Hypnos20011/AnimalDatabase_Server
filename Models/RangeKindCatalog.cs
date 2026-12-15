namespace AnimalDatabase.Api.Models;

public static class RangeKindCatalog
{
    public const string FoundIn = "foundIn";
    public const string EndemicTo = "endemicTo";
    public const int MaxEndemicRangeLength = 120;

    public static IReadOnlyList<string> Allowed { get; } = Array.AsReadOnly(new[] { FoundIn, EndemicTo });

    public static bool IsAllowed(string? rangeKind)
    {
        return Allowed.Contains(rangeKind, StringComparer.Ordinal);
    }

    public static string? ToStorage(string? rangeKind)
    {
        return rangeKind switch
        {
            FoundIn or "found_in" => "found_in",
            EndemicTo or "endemic_to" => "endemic_to",
            _ => null
        };
    }

    public static string? ToJson(string? rangeKind)
    {
        return rangeKind switch
        {
            FoundIn or "found_in" => FoundIn,
            EndemicTo or "endemic_to" => EndemicTo,
            _ => null
        };
    }
}