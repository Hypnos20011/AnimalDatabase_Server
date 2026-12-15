using System.Globalization;
using System.Text.RegularExpressions;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public static class ExtinctAnimalWikipediaDraftMapper
{
    private static readonly Regex MeaningPattern = new(
        """(?:means|meaning)\s+"([^"]{1,200})"|name means\s+([^.]{1,200})""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex LivedPattern = new(
        @"(\d+(?:\.\d+)?)\s*(?:to|and|–|-)\s*(\d+(?:\.\d+)?)\s*million years",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly (string Word, string Diet)[] Diets =
    [
        ("insectivore", "insectivore"), ("insectivorous", "insectivore"),
        ("piscivore", "piscivore"), ("piscivorous", "piscivore"),
        ("omnivore", "omnivore"), ("omnivorous", "omnivore"),
        ("herbivore", "herbivore"), ("herbivorous", "herbivore"),
        ("carnivore", "carnivore"), ("carnivorous", "carnivore")
    ];

    private static readonly (string Word, string Locomotion)[] Locomotion =
    [
        ("quadrupedal", "quadrupedal"), ("bipedal", "bipedal"), ("facultative", "facultative"),
        ("flew", "flying"), ("flying", "flying"), ("swimmer", "swimming"), ("swimming", "swimming")
    ];

    private static readonly (string Word, string Clade)[] Clades =
    [
        ("theropod", "Theropoda"), ("sauropod", "Sauropodomorpha"), ("ornithopod", "Ornithopoda"),
        ("ceratopsian", "Ceratopsia"), ("stegosaur", "Stegosauria"), ("ankylosaur", "Ankylosauria"),
        ("pachycephalosaur", "Pachycephalosauria"), ("pterosaur", "Pterosauria"),
        ("ichthyosaur", "Ichthyosauria"), ("plesiosaur", "Plesiosauria"), ("mosasaur", "Mosasauria"),
        ("pseudosuch", "Pseudosuchia")
    ];

    private static readonly (string Word, string Group)[] Groups =
    [
        ("pterosaur", "pterosaur"), ("ichthyosaur", "marine reptile"), ("plesiosaur", "marine reptile"),
        ("mosasaur", "marine reptile"), ("trilobite", "invertebrate"), ("theropod", "dinosaur"),
        ("sauropod", "dinosaur"), ("ceratopsian", "dinosaur"), ("stegosaur", "dinosaur"),
        ("ornithopod", "dinosaur"), ("ankylosaur", "dinosaur"), ("mammal", "mammal"),
        ("bird", "bird"), ("amphibian", "amphibian")
    ];

    public static ExtinctAnimalWikipediaDraft Map(WikipediaImportResult result)
    {
        var draft = new ExtinctAnimalWikipediaDraft
        {
            CommonName = result.CommonName,
            ScientificName = result.ScientificName,
            Family = result.Family,
            LengthMmMin = result.LengthMmMin,
            LengthMmMax = result.LengthMmMax,
            HeightMmMin = result.HeightMmMin,
            HeightMmMax = result.HeightMmMax,
            WeightGramsMin = result.WeightGramsMin,
            WeightGramsMax = result.WeightGramsMax,
            Profile = result.Profile,
            SourceUrl = result.SourceUrl,
            Warnings = result.Warnings.ToList()
        };
        if (!string.IsNullOrWhiteSpace(result.ImageUrl))
        {
            draft.Thumbnail = new ExtinctAnimalThumbnailCandidate
            {
                Url = result.ImageUrl,
                Attribution = result.Attribution,
                SourcePageUrl = result.SourcePageUrl,
                LicenseName = result.LicenseName,
                LicenseUrl = result.LicenseUrl
            };
        }

        ApplyText(draft, result.Profile);
        return draft;
    }

    internal static void ApplyText(ExtinctAnimalWikipediaDraft draft, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var meaning = MeaningPattern.Match(text);
        if (meaning.Success)
        {
            draft.NameMeaning = (meaning.Groups[1].Success ? meaning.Groups[1].Value : meaning.Groups[2].Value)
                .Trim().Trim('"', '“', '”').TrimEnd('.').Trim();
        }

        var periods = ExtinctAnimalPeriodCatalog.Allowed
            .Where(period => text.Contains(period, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (periods.Length == 1)
        {
            draft.Period = periods[0];
        }

        var stages = ExtinctAnimalStageCatalog.Allowed
            .Where(stage => text.Contains(stage, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(stage => stage.Length)
            .ToArray();
        if (stages.Length == 1)
        {
            draft.PeriodStage = stages[0];
        }
        else if (draft.Period is not null)
        {
            var epoch = stages.FirstOrDefault(stage =>
                stage.EndsWith(draft.Period, StringComparison.Ordinal) && stage.Contains(' '));
            var age = stages.FirstOrDefault(stage => !stage.Contains(' '));
            if (epoch is not null && age is not null)
            {
                draft.PeriodStage = $"{epoch} ({age})";
            }
        }

        var lived = LivedPattern.Match(text);
        if (lived.Success &&
            decimal.TryParse(lived.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var first) &&
            decimal.TryParse(lived.Groups[2].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var second))
        {
            draft.LivedMyaMin = Math.Min(first, second);
            draft.LivedMyaMax = Math.Max(first, second);
        }

        draft.Diet = Single(text, Diets);
        draft.Locomotion = Single(text, Locomotion);
        draft.Clade = Single(text, Clades);
        draft.Group = Single(text, Groups);
    }

    private static string? Single(string text, (string Word, string Value)[] words)
    {
        string? found = null;
        foreach (var (word, value) in words)
        {
            if (!text.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (found is not null && found != value)
            {
                return null;
            }

            found = value;
        }

        return found;
    }
}
