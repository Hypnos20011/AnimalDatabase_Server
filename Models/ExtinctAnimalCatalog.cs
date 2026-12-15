namespace AnimalDatabase.Api.Models;

public static class ExtinctAnimalPeriodCatalog
{
    public static readonly string[] Allowed =
    [
        "Ediacaran",
        "Cambrian",
        "Ordovician",
        "Silurian",
        "Devonian",
        "Carboniferous",
        "Permian",
        "Triassic",
        "Jurassic",
        "Cretaceous",
        "Paleogene",
        "Neogene",
        "Quaternary"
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

public static class ExtinctAnimalDietCatalog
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

public static class ExtinctAnimalLocomotionCatalog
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

public static class ExtinctAnimalStageCatalog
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
        "Cenomanian", "Turonian", "Coniacian", "Santonian", "Campanian", "Maastrichtian",
        "Paleocene", "Eocene", "Oligocene", "Miocene", "Pliocene", "Pleistocene", "Holocene"
    ];
}

public static class ExtinctAnimalGroupCatalog
{
    public static readonly string[] Allowed =
    [
        "dinosaur",
        "pterosaur",
        "marine reptile",
        "synapsid",
        "mammal",
        "bird",
        "fish",
        "amphibian",
        "invertebrate",
        "other"
    ];

    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return Allowed.FirstOrDefault(group => group.Equals(trimmed, StringComparison.OrdinalIgnoreCase)) ?? trimmed;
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
        error = $"Group must be one of: {string.Join(", ", Allowed)}.";
        return false;
    }
}

public static class ExtinctAnimalCladeCatalog
{
    public static readonly string[] Allowed =
    [
        "ExtinctAnimalia", "Saurischia", "Ornithischia", "Theropoda", "Sauropodomorpha", "Ornithopoda",
        "Thyreophora", "Marginocephalia", "Ceratopsia", "Pachycephalosauria", "Stegosauria", "Ankylosauria",
        "Avialae", "Pterosauria", "Ichthyosauria", "Sauropterygia", "Plesiosauria", "Mosasauria", "Pseudosuchia"
    ];
}

public static class ExtinctAnimalUnknownFactCatalog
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
