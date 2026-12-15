namespace AnimalDatabase.Api.Models;

public static class DinosaurPeriodCatalog
{
    public static readonly string[] Allowed =
    [
        "Carboniferous",
        "Permian",
        "Triassic",
        "Jurassic",
        "Cretaceous"
    ];

    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return Allowed.FirstOrDefault(period => period.Equals(trimmed, StringComparison.OrdinalIgnoreCase)) ?? trimmed;
    }

    public static bool IsAllowed(string? value)
    {
        return value is not null && Allowed.Contains(value, StringComparer.Ordinal);
    }

    public static bool TryNormalizeFilter(string? value, out string? normalized, out string? error)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            normalized = null;
            error = null;
            return true;
        }

        normalized = Normalize(value);
        if (IsAllowed(normalized))
        {
            error = null;
            return true;
        }

        normalized = null;
        error = $"Period must be one of: {string.Join(", ", Allowed)}.";
        return false;
    }
}

public static class DinosaurDietCatalog
{
    public static readonly string[] Allowed =
    [
        "herbivore",
        "carnivore",
        "omnivore",
        "piscivore",
        "insectivore"
    ];

    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return Allowed.FirstOrDefault(diet => diet.Equals(trimmed, StringComparison.OrdinalIgnoreCase)) ?? trimmed;
    }

    public static bool IsAllowed(string? value)
    {
        return value is not null && Allowed.Contains(value, StringComparer.Ordinal);
    }

    public static bool TryNormalizeFilter(string? value, out string? normalized, out string? error)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            normalized = null;
            error = null;
            return true;
        }

        normalized = Normalize(value);
        if (IsAllowed(normalized))
        {
            error = null;
            return true;
        }

        normalized = null;
        error = $"Diet must be one of: {string.Join(", ", Allowed)}.";
        return false;
    }
}

public static class DinosaurLocomotionCatalog
{
    public static readonly string[] Allowed =
    [
        "bipedal",
        "quadrupedal",
        "facultative",
        "flying",
        "swimming"
    ];

    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return Allowed.FirstOrDefault(locomotion =>
            locomotion.Equals(trimmed, StringComparison.OrdinalIgnoreCase)) ?? trimmed;
    }

    public static bool IsAllowed(string? value)
    {
        return value is not null && Allowed.Contains(value, StringComparer.Ordinal);
    }
}

public static class DinosaurStageCatalog
{
    public static readonly string[] Allowed =
    [
        "Early Carboniferous", "Late Carboniferous",
        "Early Permian", "Middle Permian", "Late Permian",
        "Early Triassic", "Middle Triassic", "Late Triassic",
        "Carnian", "Norian", "Rhaetian",
        "Early Jurassic", "Middle Jurassic", "Late Jurassic",
        "Hettangian", "Sinemurian", "Pliensbachian", "Toarcian",
        "Aalenian", "Bajocian", "Bathonian", "Callovian",
        "Oxfordian", "Kimmeridgian", "Tithonian",
        "Early Cretaceous", "Late Cretaceous",
        "Berriasian", "Valanginian", "Hauterivian", "Barremian", "Aptian", "Albian",
        "Cenomanian", "Turonian", "Coniacian", "Santonian", "Campanian", "Maastrichtian"
    ];
}

public static class DinosaurCladeCatalog
{
    public static readonly string[] Allowed =
    [
        "Dinosauria", "Saurischia", "Ornithischia", "Theropoda", "Sauropodomorpha", "Ornithopoda",
        "Thyreophora", "Marginocephalia", "Ceratopsia", "Pachycephalosauria", "Stegosauria", "Ankylosauria",
        "Avialae", "Pterosauria", "Ichthyosauria", "Sauropterygia", "Plesiosauria", "Mosasauria", "Pseudosuchia"
    ];
}

public static class DinosaurUnknownFactCatalog
{
    private static readonly IReadOnlyDictionary<string, string> Labels =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["length"] = "Body length",
            ["wingspan"] = "Wingspan",
            ["height"] = "Height",
            ["weight"] = "Weight",
            ["lived"] = "Lived (millions of years ago)"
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
