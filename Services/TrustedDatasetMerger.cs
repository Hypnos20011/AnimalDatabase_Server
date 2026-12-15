using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public static class TrustedDatasetMerger
{
    private static readonly HashSet<string> AcceptedLengthKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "total", "head_body", "snout_vent", "carapace", "standard", "fork"
    };

    public static void Apply(WikipediaImportResult result, IReadOnlyList<TraitDatasetMatch> datasets)
    {
        result.FactSources = [];
        AddWikipediaSourceIfPresent(result, "length", result.LengthMmMin, result.LengthMmMax);
        AddWikipediaSourceIfPresent(result, "height", result.HeightMmMin, result.HeightMmMax);
        AddWikipediaSourceIfPresent(result, "weight", result.WeightGramsMin, result.WeightGramsMax);
        AddWikipediaSourceIfPresent(result, "lifespan", result.LifespanMonthsMin, result.LifespanMonthsMax);

        ApplyLength(result, datasets);
        ApplyWeight(result, datasets);
        var fallback = FindLifespanFallback(result, datasets);
        ApplyLowQualityAnAgeFallback(result, fallback);
    }

    public static void ApplyLowQualityAnAgeFallback(WikipediaImportResult result, TraitDatasetMatch? dataset)
    {
        if (dataset is null || result.LifespanMonthsMin is not null || result.LifespanMonthsMax is not null)
        {
            return;
        }

        UseLifespan(result, dataset, true);
    }

    public static void AddEolSources(WikipediaImportResult result, IReadOnlySet<string> factsWithExistingSources)
    {
        AddEolSourceIfNew(result, "length", factsWithExistingSources, result.LengthMmMin, result.LengthMmMax);
        AddEolSourceIfNew(result, "weight", factsWithExistingSources, result.WeightGramsMin, result.WeightGramsMax);
        AddEolSourceIfNew(result, "lifespan", factsWithExistingSources, result.LifespanMonthsMin,
            result.LifespanMonthsMax);
    }

    private static void ApplyLength(WikipediaImportResult result, IReadOnlyList<TraitDatasetMatch> datasets)
    {
        var dataset = FindDataset(result.TaxonomicClass, "length", datasets,
            row => HasPositiveRoundedValue(row.LengthMm, UnitConversion.RoundLengthMillimetres)
                   && row.LengthKind is not null && AcceptedLengthKinds.Contains(row.LengthKind));
        if (dataset is null)
        {
            return;
        }

        var value = UnitConversion.RoundLengthMillimetres(dataset.LengthMm!.Value);
        if (value <= 0)
        {
            return;
        }

        WarnIfReplaced(result, "Length", result.LengthMmMin, result.LengthMmMax, value, dataset);
        result.LengthMmMin = KeepMinimumAtOrBelow(result.LengthMmMin, value);
        result.LengthMmMax = value;
        ReplaceSource(result, CreateDatasetSource("length", dataset, dataset.LengthKind));
    }

    private static void ApplyWeight(WikipediaImportResult result, IReadOnlyList<TraitDatasetMatch> datasets)
    {
        var dataset = FindDataset(result.TaxonomicClass, "weight", datasets,
            row => HasPositiveRoundedValue(row.MassGrams, UnitConversion.RoundGrams));
        if (dataset is null)
        {
            return;
        }

        var value = UnitConversion.RoundGrams(dataset.MassGrams!.Value);
        if (value <= 0)
        {
            return;
        }

        WarnIfReplaced(result, "Weight", result.WeightGramsMin, result.WeightGramsMax, value, dataset);
        result.WeightGramsMin = KeepMinimumAtOrBelow(result.WeightGramsMin, value);
        result.WeightGramsMax = value;
        ReplaceSource(result, CreateDatasetSource("weight", dataset, dataset.MassKind));
    }

    private static TraitDatasetMatch? FindLifespanFallback(WikipediaImportResult result,
        IReadOnlyList<TraitDatasetMatch> datasets)
    {
        TraitDatasetMatch? lowQualityAnAge = null;
        foreach (var datasetKey in TrustedDatasetPriorityCatalog.GetDatasetKeys(result.TaxonomicClass, "lifespan"))
        {
            var dataset = datasets.FirstOrDefault(row =>
                row.DatasetKey.Equals(datasetKey, StringComparison.OrdinalIgnoreCase));
            if (dataset is null || !HasPositiveRoundedValue(dataset.LifespanMonths, UnitConversion.RoundMonths))
            {
                continue;
            }

            var isLowQualityAnAge = datasetKey.Equals("anage", StringComparison.OrdinalIgnoreCase)
                                    && IsLowQuality(dataset.DataQuality);
            if (isLowQualityAnAge)
            {
                lowQualityAnAge ??= dataset;
                continue;
            }

            UseLifespan(result, dataset, false);
            return null;
        }

        return lowQualityAnAge;
    }

    private static void UseLifespan(WikipediaImportResult result, TraitDatasetMatch dataset, bool lowQualityFallback)
    {
        var value = UnitConversion.RoundMonths(dataset.LifespanMonths!.Value);
        if (value <= 0)
        {
            return;
        }

        WarnIfReplaced(result, "Lifespan", result.LifespanMonthsMin, result.LifespanMonthsMax, value, dataset);
        result.LifespanMonthsMin = KeepMinimumAtOrBelow(result.LifespanMonthsMin, value);
        result.LifespanMonthsMax = value;
        ReplaceSource(result, CreateDatasetSource("lifespan", dataset, dataset.LifespanOrigin));
        if (lowQualityFallback)
        {
            result.Warnings.Add("Lifespan: AnAge data quality is low or questionable; used as a fallback.");
        }
    }

    private static TraitDatasetMatch? FindDataset(string? taxonomicClass, string fact,
        IReadOnlyList<TraitDatasetMatch> datasets, Func<TraitDatasetMatch, bool> hasValue)
    {
        foreach (var datasetKey in TrustedDatasetPriorityCatalog.GetDatasetKeys(taxonomicClass, fact))
        {
            var dataset = datasets.FirstOrDefault(row =>
                row.DatasetKey.Equals(datasetKey, StringComparison.OrdinalIgnoreCase));
            if (dataset is not null && hasValue(dataset))
            {
                return dataset;
            }
        }

        return null;
    }

    private static AnimalFactSource CreateDatasetSource(string fact, TraitDatasetMatch dataset, string? detail)
    {
        return new AnimalFactSource
        {
            Fact = fact,
            SourceKind = "dataset",
            DatasetKey = dataset.DatasetKey,
            Label = string.IsNullOrWhiteSpace(dataset.Label) ? dataset.DatasetKey : dataset.Label,
            SourceUrl = dataset.SourceUrl,
            Detail = detail,
            LicenceName = dataset.LicenceName,
            LicenceUrl = dataset.LicenceUrl,
            Citation = dataset.Citation,
            NonCommercialOnly = dataset.NonCommercialOnly
        };
    }

    private static void AddWikipediaSourceIfPresent(WikipediaImportResult result, string fact, decimal? min,
        decimal? max)
    {
        if (min is null && max is null)
        {
            return;
        }

        result.FactSources.Add(new AnimalFactSource
        {
            Fact = fact,
            SourceKind = "wikipedia",
            Label = "Wikipedia",
            SourceUrl = result.SourceUrl
        });
    }

    private static void AddEolSourceIfNew(WikipediaImportResult result, string fact,
        IReadOnlySet<string> factsWithExistingSources, decimal? min, decimal? max)
    {
        if (factsWithExistingSources.Contains(fact) || (min is null && max is null))
        {
            return;
        }

        result.FactSources.Add(new AnimalFactSource
        {
            Fact = fact,
            SourceKind = "eol",
            Label = "EOL"
        });
    }

    private static void ReplaceSource(WikipediaImportResult result, AnimalFactSource source)
    {
        result.FactSources.RemoveAll(item => item.Fact.Equals(source.Fact, StringComparison.OrdinalIgnoreCase));
        result.FactSources.Add(source);
    }

    private static void WarnIfReplaced(WikipediaImportResult result, string label, decimal? min, decimal? max,
        decimal value, TraitDatasetMatch dataset)
    {
        if (min is null && max is null)
        {
            return;
        }

        var existingLow = min ?? max!.Value;
        var existingHigh = max ?? min!.Value;
        if (value >= existingLow && value <= existingHigh)
        {
            return;
        }

        var previous = min.HasValue && max.HasValue && min != max ? $"{min} - {max}" : $"{min ?? max}";
        var sourceLabel = string.IsNullOrWhiteSpace(dataset.Label) ? dataset.DatasetKey : dataset.Label;
        result.Warnings.Add($"{label}: Wikipedia says {previous}, used {sourceLabel} {value}");
    }

    private static bool HasPositiveRoundedValue(decimal? value, Func<decimal, decimal> round)
    {
        return value is > 0 && round(value.Value) > 0;
    }

    private static decimal? KeepMinimumAtOrBelow(decimal? minimum, decimal maximum)
    {
        return minimum is not null && minimum <= maximum ? minimum : null;
    }

    private static bool IsLowQuality(string? quality)
    {
        return quality?.Trim().Equals("low", StringComparison.OrdinalIgnoreCase) == true
               || quality?.Trim().Equals("questionable", StringComparison.OrdinalIgnoreCase) == true;
    }
}