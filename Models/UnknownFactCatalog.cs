namespace AnimalDatabase.Api.Models;

public static class UnknownFactCatalog
{
    private static readonly IReadOnlyDictionary<string, string> Labels =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["length"] = "Body length",
            ["wingspan"] = "Wingspan",
            ["legSpan"] = "Leg span",
            ["height"] = "Shoulder height",
            ["weight"] = "Weight",
            ["lifespan"] = "Lifespan"
        };

    public static IReadOnlyList<string> Keys { get; } = Array.AsReadOnly(Labels.Keys.ToArray());

    public static bool TryGetLabel(string? key, out string label)
    {
        if (key is not null && Labels.TryGetValue(key, out label!))
        {
            return true;
        }

        label = string.Empty;
        return false;
    }
}