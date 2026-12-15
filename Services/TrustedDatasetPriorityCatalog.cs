namespace AnimalDatabase.Api.Services;

public static class TrustedDatasetPriorityCatalog
{
    private static readonly IReadOnlyDictionary<(string TaxonomicClass, string Fact), IReadOnlyList<string>>
        Priorities =
            new Dictionary<(string TaxonomicClass, string Fact), IReadOnlyList<string>>
            {
                [("mammal", "length")] = Array.AsReadOnly(["combine"]),
                [("mammal", "weight")] = Array.AsReadOnly(["combine", "anage", "sealifebase"]),
                [("mammal", "lifespan")] = Array.AsReadOnly(["anage", "combine", "sealifebase"]),
                [("bird", "length")] = Array.AsReadOnly(["sealifebase"]),
                [("bird", "weight")] = Array.AsReadOnly(["avonet", "anage", "sealifebase"]),
                [("bird", "lifespan")] = Array.AsReadOnly(["anage"]),
                [("reptile", "length")] = Array.AsReadOnly(["repttraits"]),
                [("reptile", "weight")] = Array.AsReadOnly(["repttraits", "anage"]),
                [("reptile", "lifespan")] = Array.AsReadOnly(["anage", "repttraits"]),
                [("amphibian", "length")] = Array.AsReadOnly(["amphibio"]),
                [("amphibian", "weight")] = Array.AsReadOnly(["amphibio", "anage"]),
                [("amphibian", "lifespan")] = Array.AsReadOnly(["anage", "amphibio"]),
                [("fish", "length")] = Array.AsReadOnly(["fishbase"]),
                [("fish", "weight")] = Array.AsReadOnly(["fishbase", "anage"]),
                [("fish", "lifespan")] = Array.AsReadOnly(["fishbase", "anage"]),
                [("invertebrate", "length")] = Array.AsReadOnly(["sealifebase"]),
                [("invertebrate", "weight")] = Array.AsReadOnly(["sealifebase"]),
                [("invertebrate", "lifespan")] = Array.AsReadOnly(["anage", "sealifebase"])
            };

    private static readonly IReadOnlyList<string> UnknownLifespanPriority = Array.AsReadOnly(["anage"]);

    public static IReadOnlyList<string> GetDatasetKeys(string? taxonomicClass, string fact)
    {
        var normalizedClass = taxonomicClass?.Trim().ToLowerInvariant();
        var normalizedFact = fact.Trim().ToLowerInvariant();
        if (normalizedClass is "bird" or "mammal" or "reptile" or "amphibian" or "fish" or "invertebrate")
        {
            return Priorities.GetValueOrDefault((normalizedClass, normalizedFact), Array.Empty<string>());
        }

        return normalizedFact == "lifespan" ? UnknownLifespanPriority : Array.Empty<string>();
    }
}