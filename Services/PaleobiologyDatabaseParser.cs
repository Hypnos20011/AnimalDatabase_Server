using System.Globalization;
using System.Text.Json;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public static class PaleobiologyDatabaseParser
{
    private static readonly Dictionary<string, string> StagePeriods = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Early Carboniferous"] = "Carboniferous", ["Late Carboniferous"] = "Carboniferous",
        ["Mississippian"] = "Carboniferous", ["Pennsylvanian"] = "Carboniferous",
        ["Early Permian"] = "Permian", ["Middle Permian"] = "Permian", ["Late Permian"] = "Permian",
        ["Cisuralian"] = "Permian", ["Guadalupian"] = "Permian", ["Lopingian"] = "Permian",
        ["Early Triassic"] = "Triassic", ["Middle Triassic"] = "Triassic", ["Late Triassic"] = "Triassic",
        ["Induan"] = "Triassic", ["Olenekian"] = "Triassic", ["Anisian"] = "Triassic", ["Ladinian"] = "Triassic",
        ["Carnian"] = "Triassic", ["Norian"] = "Triassic", ["Rhaetian"] = "Triassic",
        ["Early Jurassic"] = "Jurassic", ["Middle Jurassic"] = "Jurassic", ["Late Jurassic"] = "Jurassic",
        ["Hettangian"] = "Jurassic", ["Sinemurian"] = "Jurassic", ["Pliensbachian"] = "Jurassic",
        ["Toarcian"] = "Jurassic", ["Aalenian"] = "Jurassic", ["Bajocian"] = "Jurassic",
        ["Bathonian"] = "Jurassic", ["Callovian"] = "Jurassic", ["Oxfordian"] = "Jurassic",
        ["Kimmeridgian"] = "Jurassic", ["Tithonian"] = "Jurassic",
        ["Early Cretaceous"] = "Cretaceous", ["Late Cretaceous"] = "Cretaceous",
        ["Berriasian"] = "Cretaceous", ["Valanginian"] = "Cretaceous", ["Hauterivian"] = "Cretaceous",
        ["Barremian"] = "Cretaceous", ["Aptian"] = "Cretaceous", ["Albian"] = "Cretaceous",
        ["Cenomanian"] = "Cretaceous", ["Turonian"] = "Cretaceous", ["Coniacian"] = "Cretaceous",
        ["Santonian"] = "Cretaceous",         ["Campanian"] = "Cretaceous", ["Maastrichtian"] = "Cretaceous",
        ["Paleocene"] = "Paleogene", ["Eocene"] = "Paleogene", ["Oligocene"] = "Paleogene",
        ["Miocene"] = "Neogene", ["Pliocene"] = "Neogene",
        ["Pleistocene"] = "Quaternary", ["Holocene"] = "Quaternary"
    };

    private static readonly Dictionary<string, string> EpochOfStage = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Carnian"] = "Late Triassic", ["Norian"] = "Late Triassic", ["Rhaetian"] = "Late Triassic",
        ["Hettangian"] = "Early Jurassic", ["Sinemurian"] = "Early Jurassic",
        ["Pliensbachian"] = "Early Jurassic", ["Toarcian"] = "Early Jurassic",
        ["Aalenian"] = "Middle Jurassic", ["Bajocian"] = "Middle Jurassic",
        ["Bathonian"] = "Middle Jurassic", ["Callovian"] = "Middle Jurassic",
        ["Oxfordian"] = "Late Jurassic", ["Kimmeridgian"] = "Late Jurassic", ["Tithonian"] = "Late Jurassic",
        ["Berriasian"] = "Early Cretaceous", ["Valanginian"] = "Early Cretaceous",
        ["Hauterivian"] = "Early Cretaceous", ["Barremian"] = "Early Cretaceous",
        ["Aptian"] = "Early Cretaceous", ["Albian"] = "Early Cretaceous",
        ["Cenomanian"] = "Late Cretaceous", ["Turonian"] = "Late Cretaceous",
        ["Coniacian"] = "Late Cretaceous", ["Santonian"] = "Late Cretaceous",
        ["Campanian"] = "Late Cretaceous", ["Maastrichtian"] = "Late Cretaceous",
        ["Paleocene"] = "Paleogene", ["Eocene"] = "Paleogene", ["Oligocene"] = "Paleogene",
        ["Miocene"] = "Neogene", ["Pliocene"] = "Neogene",
        ["Pleistocene"] = "Quaternary", ["Holocene"] = "Quaternary"
    };

    private static readonly Dictionary<string, string> CountryAreas = new(StringComparer.OrdinalIgnoreCase)
    {
        ["US"] = "north america", ["CA"] = "north america", ["MX"] = "north america", ["GL"] = "north america",
        ["BR"] = "south america", ["AR"] = "south america", ["CL"] = "south america", ["PE"] = "south america",
        ["BO"] = "south america", ["CO"] = "south america", ["VE"] = "south america", ["EC"] = "south america",
        ["UY"] = "south america", ["PY"] = "south america", ["GY"] = "south america",
        ["GB"] = "europe", ["IE"] = "europe", ["FR"] = "europe", ["DE"] = "europe", ["ES"] = "europe",
        ["PT"] = "europe", ["IT"] = "europe", ["NL"] = "europe", ["BE"] = "europe", ["CH"] = "europe",
        ["AT"] = "europe", ["PL"] = "europe", ["CZ"] = "europe", ["HU"] = "europe", ["RO"] = "europe",
        ["SE"] = "europe", ["NO"] = "europe", ["DK"] = "europe", ["FI"] = "europe",
        ["ZA"] = "africa", ["NA"] = "africa", ["TZ"] = "africa", ["KE"] = "africa", ["MA"] = "africa",
        ["NE"] = "africa", ["MG"] = "africa", ["AO"] = "africa", ["ET"] = "africa",
        ["CN"] = "asia", ["MN"] = "asia", ["IN"] = "asia", ["JP"] = "asia", ["KZ"] = "asia", ["TH"] = "asia",
        ["MM"] = "asia", ["LA"] = "asia", ["VN"] = "asia", ["PK"] = "asia", ["UZ"] = "asia", ["IR"] = "asia",
        ["AU"] = "oceania", ["NZ"] = "oceania", ["PG"] = "oceania",
        ["AQ"] = "antarctica"
    };

    public static ExtinctAnimalSuggestionResponse Parse(string scientificName, string taxonJson, string? occurrenceJson)
    {
        var response = new ExtinctAnimalSuggestionResponse { ScientificName = scientificName.Trim() };
        using var taxonDocument = JsonDocument.Parse(taxonJson);
        var record = FirstRecord(taxonDocument.RootElement);
        if (record is null)
        {
            response.Warnings.Add("No Paleobiology Database taxon matched that name.");
            return response;
        }

        response.Found = true;
        var taxon = record.Value;
        var taxonNo = TaxonNumber(Text(taxon, "oid", "taxon_no"));
        response.SourceUrl = taxonNo is null
            ? "https://paleobiodb.org/data1.2/taxa/single.json?name=" + Uri.EscapeDataString(response.ScientificName)
            : "https://paleobiodb.org/classic/basicTaxonInfo?taxon_no=" + taxonNo;

        var fields = response.Suggestions;
        fields.Family = Text(taxon, "fml", "family");
        fields.Clade = CatalogClade(Text(taxon, "odl", "order"), Text(taxon, "clade"));
        fields.Group = GroupFromClassification(Text(taxon, "cll", "class"), Text(taxon, "odl", "order"),
            Text(taxon, "phl", "phylum"), fields.Clade);
        var earlyInterval = Text(taxon, "oei", "early_interval");
        var lateInterval = Text(taxon, "oli", "late_interval");
        fields.Period = SharedPeriod(earlyInterval, lateInterval);
        fields.PeriodStage = StageLabel(earlyInterval, lateInterval);
        var older = Number(taxon, "fea", "early_age", "firstapp_max_ma");
        var younger = Number(taxon, "lla", "late_age", "lastapp_min_ma");
        if (older is not null || younger is not null)
        {
            var values = new[] { older, younger }.Where(value => value is not null).Select(value => value!.Value)
                .ToArray();
            fields.LivedMyaMin = values.Min();
            fields.LivedMyaMax = values.Max();
        }

        var diet = Text(taxon, "jdt", "diet")?.Trim().ToLowerInvariant();
        if (ExtinctAnimalDietCatalog.IsAllowed(diet))
        {
            fields.Diet = diet;
        }

        ApplyOccurrences(fields, occurrenceJson);
        AddSources(response);
        return response;
    }

    private static void ApplyOccurrences(ExtinctAnimalSuggestionFields fields, string? occurrenceJson)
    {
        if (string.IsNullOrWhiteSpace(occurrenceJson))
        {
            return;
        }

        using var document = JsonDocument.Parse(occurrenceJson);
        var areas = new List<string>();
        var places = new List<string>();
        foreach (var record in Records(document.RootElement))
        {
            var code = Text(record, "cc2", "cc", "country_code");
            if (code is not null && CountryAreas.TryGetValue(code, out var area) &&
                !areas.Contains(area, StringComparer.Ordinal))
            {
                areas.Add(area);
            }

            var state = Text(record, "stp", "state");
            var country = Text(record, "cnm", "country");
            var place = string.Join(", ", new[] { state, country }.Where(part => !string.IsNullOrWhiteSpace(part)));
            if (place.Length > 0 && !places.Contains(place, StringComparer.OrdinalIgnoreCase))
            {
                places.Add(place);
            }
        }

        fields.FossilAreas = areas;
        fields.FossilRegion = places.Count is > 0 and <= 3 ? string.Join("; ", places) : null;
    }

    private static void AddSources(ExtinctAnimalSuggestionResponse response)
    {
        var fields = response.Suggestions;
        Add(response, "lived", fields.LivedMyaMin is not null || fields.LivedMyaMax is not null, "Appearance age");
        Add(response, "period", fields.Period is not null || fields.PeriodStage is not null, fields.PeriodStage);
        Add(response, "diet", fields.Diet is not null, fields.Diet);
        Add(response, "range", fields.FossilAreas.Count > 0 || fields.FossilRegion is not null, fields.FossilRegion);
    }

    private static void Add(ExtinctAnimalSuggestionResponse response, string fact, bool include, string? detail)
    {
        if (!include || response.FactSources.Any(source => source.Fact == fact))
        {
            return;
        }

        response.FactSources.Add(new AnimalFactSource
        {
            Fact = fact,
            SourceKind = "paleobiodb",
            Label = "Paleobiology Database",
            SourceUrl = response.SourceUrl,
            Detail = detail is { Length: > 100 } ? detail[..100] : detail
        });
    }

    private static string? SharedPeriod(string? early, string? late)
    {
        StagePeriods.TryGetValue(early ?? "", out var earlyPeriod);
        StagePeriods.TryGetValue(late ?? "", out var latePeriod);
        if (earlyPeriod is not null && latePeriod is not null && earlyPeriod != latePeriod)
        {
            return null;
        }

        return earlyPeriod ?? latePeriod;
    }

    private static string? StageLabel(string? early, string? late)
    {
        if (string.IsNullOrWhiteSpace(early) && string.IsNullOrWhiteSpace(late))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(late) || early?.Equals(late, StringComparison.OrdinalIgnoreCase) == true)
        {
            return FormatStage(early ?? late!);
        }

        if (string.IsNullOrWhiteSpace(early))
        {
            return FormatStage(late);
        }

        return early.Equals(late, StringComparison.OrdinalIgnoreCase) ? FormatStage(early) : $"{early} to {late}";
    }

    private static string FormatStage(string interval)
    {
        if (EpochOfStage.TryGetValue(interval, out var epoch))
        {
            return $"{epoch} ({interval})";
        }

        return interval;
    }

    private static string? GroupFromClassification(string? taxonClass, string? order, string? phylum, string? clade)
    {
        var names = string.Join(" ", new[] { taxonClass, order, phylum, clade }.Where(name => name is not null));
        if (names.Contains("Pterosaur", StringComparison.OrdinalIgnoreCase))
        {
            return "pterosaur";
        }

        if (names.Contains("Ichthyosaur", StringComparison.OrdinalIgnoreCase) ||
            names.Contains("Plesiosaur", StringComparison.OrdinalIgnoreCase) ||
            names.Contains("Mosasaur", StringComparison.OrdinalIgnoreCase))
        {
            return "marine reptile";
        }

        if (names.Contains("Dinosauria", StringComparison.OrdinalIgnoreCase) ||
            names.Contains("Theropod", StringComparison.OrdinalIgnoreCase) ||
            names.Contains("Saurisch", StringComparison.OrdinalIgnoreCase) ||
            names.Contains("Ornithisch", StringComparison.OrdinalIgnoreCase))
        {
            return "dinosaur";
        }

        var classGroup = taxonClass?.Trim().ToLowerInvariant() switch
        {
            "mammalia" => "mammal",
            "aves" => "bird",
            "amphibia" => "amphibian",
            "actinopterygii" or "chondrichthyes" or "osteichthyes" => "fish",
            "trilobita" or "insecta" or "mollusca" or "arthropoda" => "invertebrate",
            "synapsida" => "synapsid",
            _ => null
        };
        return phylum?.Equals("Trilobita", StringComparison.OrdinalIgnoreCase) == true
            ? "invertebrate"
            : classGroup;
    }

    private static string? CatalogClade(params string?[] names)
    {
        foreach (var name in names)
        {
            if (name is null)
            {
                continue;
            }

            var match = ExtinctAnimalCladeCatalog.Allowed.FirstOrDefault(clade =>
                clade.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private static string? TaxonNumber(string? oid)
    {
        if (string.IsNullOrWhiteSpace(oid))
        {
            return null;
        }

        var digits = new string(oid.Where(char.IsDigit).ToArray());
        return digits.Length == 0 ? null : digits;
    }

    private static JsonElement? FirstRecord(JsonElement root)
    {
        foreach (var record in Records(root))
        {
            return record;
        }

        return null;
    }

    private static IEnumerable<JsonElement> Records(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("records", out var records) &&
            records.ValueKind == JsonValueKind.Array)
        {
            foreach (var record in records.EnumerateArray())
            {
                if (record.ValueKind == JsonValueKind.Object)
                {
                    yield return record;
                }
            }
        }
    }

    private static string? Text(JsonElement record, params string[] names)
    {
        foreach (var name in names)
        {
            if (record.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text.Trim();
                }
            }
        }

        return null;
    }

    private static decimal? Number(JsonElement record, params string[] names)
    {
        foreach (var name in names)
        {
            if (!record.TryGetProperty(name, out var value))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
            {
                return number;
            }

            if (value.ValueKind == JsonValueKind.String &&
                decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out number))
            {
                return number;
            }
        }

        return null;
    }
}
