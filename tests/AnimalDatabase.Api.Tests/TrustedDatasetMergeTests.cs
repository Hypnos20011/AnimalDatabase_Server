using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

public class TrustedDatasetMergeTests
{
    [Fact]
    public void Priority_catalog_covers_every_supported_class_and_fact()
    {
        var expected = new Dictionary<(string TaxonomicClass, string Fact), string[]>
        {
            [("mammal", "length")] = ["combine"],
            [("mammal", "weight")] = ["combine", "anage", "sealifebase"],
            [("mammal", "lifespan")] = ["anage", "combine", "sealifebase"],
            [("bird", "length")] = ["sealifebase"],
            [("bird", "weight")] = ["avonet", "anage", "sealifebase"],
            [("bird", "lifespan")] = ["anage"],
            [("reptile", "length")] = ["repttraits"],
            [("reptile", "weight")] = ["repttraits", "anage"],
            [("reptile", "lifespan")] = ["anage", "repttraits"],
            [("amphibian", "length")] = ["amphibio"],
            [("amphibian", "weight")] = ["amphibio", "anage"],
            [("amphibian", "lifespan")] = ["anage", "amphibio"],
            [("fish", "length")] = ["fishbase"],
            [("fish", "weight")] = ["fishbase", "anage"],
            [("fish", "lifespan")] = ["fishbase", "anage"],
            [("invertebrate", "length")] = ["sealifebase"],
            [("invertebrate", "weight")] = ["sealifebase"],
            [("invertebrate", "lifespan")] = ["anage", "sealifebase"]
        };

        foreach (var (key, value) in expected)
        {
            Assert.Equal(value, TrustedDatasetPriorityCatalog.GetDatasetKeys(key.TaxonomicClass, key.Fact));
            Assert.Equal(value, TrustedDatasetPriorityCatalog.GetDatasetKeys(key.TaxonomicClass.ToUpperInvariant(),
                key.Fact.ToUpperInvariant()));
        }

        Assert.Equal(["anage"], TrustedDatasetPriorityCatalog.GetDatasetKeys("unknown", "lifespan"));
        Assert.Empty(TrustedDatasetPriorityCatalog.GetDatasetKeys("unknown", "length"));
        foreach (var taxonomicClass in new[] { "mammal", "bird", "reptile", "amphibian", "fish", "invertebrate" })
        {
            Assert.Empty(TrustedDatasetPriorityCatalog.GetDatasetKeys(taxonomicClass, "height"));
            Assert.Empty(TrustedDatasetPriorityCatalog.GetDatasetKeys(taxonomicClass, "wingspan"));
            Assert.Empty(TrustedDatasetPriorityCatalog.GetDatasetKeys(taxonomicClass, "leg_span"));
        }
    }

    [Fact]
    public void Merger_selects_first_available_priority_and_replaces_the_whole_fact_with_a_maximum()
    {
        var result = new WikipediaImportResult
        {
            TaxonomicClass = "Mammal",
            SourceUrl = "https://en.wikipedia.org/wiki/Okapi",
            LengthMmMin = 1000m,
            LengthMmMax = 1580m,
            WeightGramsMin = 2500m,
            WeightGramsMax = 3500m,
            LifespanMonthsMin = 300m,
            LifespanMonthsMax = 400m
        };
        var datasets = new[]
        {
            Match("combine", lengthMm: 1417.22m, lengthKind: "head_body", massGrams: 0),
            Match("anage", massGrams: 3000m, massKind: "adult", lifespanMonths: 360m,
                lifespanOrigin: "wild", dataQuality: "High"),
            Match("sealifebase", massGrams: 4000m, massKind: "max")
        };

        TrustedDatasetMerger.Apply(result, datasets);

        Assert.Equal(1000m, result.LengthMmMin);
        Assert.Equal(1417.22m, result.LengthMmMax);
        Assert.Equal(2500m, result.WeightGramsMin);
        Assert.Equal(3000m, result.WeightGramsMax);
        Assert.Equal(300m, result.LifespanMonthsMin);
        Assert.Equal(360m, result.LifespanMonthsMax);
        Assert.Empty(result.Warnings);
        var sources = result.FactSources.ToDictionary(source => source.Fact);
        Assert.Equal("combine", sources["length"].DatasetKey);
        Assert.Equal("head_body", sources["length"].Detail);
        Assert.Equal("anage", sources["weight"].DatasetKey);
        Assert.Equal("adult", sources["weight"].Detail);
        Assert.Equal("wild", sources["lifespan"].Detail);
    }

    [Fact]
    public void Single_dataset_values_fill_only_max_when_there_is_no_compatible_minimum()
    {
        var result = new WikipediaImportResult { TaxonomicClass = "fish" };

        TrustedDatasetMerger.Apply(result,
        [
            Match("fishbase", lengthMm: 457m, lengthKind: "total", massGrams: 1442m, massKind: "max",
                lifespanMonths: 120m, lifespanOrigin: "wild")
        ]);

        Assert.Null(result.LengthMmMin);
        Assert.Equal(457m, result.LengthMmMax);
        Assert.Null(result.WeightGramsMin);
        Assert.Equal(1442m, result.WeightGramsMax);
        Assert.Null(result.LifespanMonthsMin);
        Assert.Equal(120m, result.LifespanMonthsMax);
        Assert.Equal("total", result.FactSources.Single(source => source.Fact == "length").Detail);
        Assert.Equal("max", result.FactSources.Single(source => source.Fact == "weight").Detail);
        Assert.Equal("wild", result.FactSources.Single(source => source.Fact == "lifespan").Detail);
    }

    [Fact]
    public void Anage_supplies_unknown_class_lifespan_but_not_unsupported_weight()
    {
        var result = new WikipediaImportResult { TaxonomicClass = "unknown" };

        TrustedDatasetMerger.Apply(result,
            [Match("anage", massGrams: 1250m, massKind: "adult", lifespanMonths: 195.6m)]);

        Assert.Null(result.WeightGramsMax);
        Assert.Equal(195.6m, result.LifespanMonthsMax);
        Assert.Equal("lifespan", Assert.Single(result.FactSources).Fact);
        Assert.Equal("anage", Assert.Single(result.FactSources).DatasetKey);
    }

    [Fact]
    public void Anage_fennec_values_use_canonical_grams_and_months_when_no_higher_priority_row_exists()
    {
        var result = new WikipediaImportResult { TaxonomicClass = "mammal" };

        TrustedDatasetMerger.Apply(result,
        [
            Match("anage", massGrams: 1250m, massKind: "adult", lifespanMonths: 195.6m,
                lifespanOrigin: "wild", dataQuality: "High")
        ]);

        Assert.Equal(1250m, result.WeightGramsMax);
        Assert.Equal(195.6m, result.LifespanMonthsMax);
        Assert.Equal("adult", result.FactSources.Single(source => source.Fact == "weight").Detail);
    }

    [Fact]
    public void Anage_naked_mole_rat_lifespan_uses_the_canonical_month_value()
    {
        var result = new WikipediaImportResult { TaxonomicClass = "mammal" };

        TrustedDatasetMerger.Apply(result, [Match("anage", lifespanMonths: 372m, dataQuality: "High")]);

        Assert.Equal(372m, result.LifespanMonthsMax);
        Assert.Equal("anage", Assert.Single(result.FactSources).DatasetKey);
    }

    [Theory]
    [InlineData("total")]
    [InlineData("head_body")]
    [InlineData("snout_vent")]
    [InlineData("carapace")]
    [InlineData("standard")]
    [InlineData("fork")]
    public void Accepted_length_kind_is_preserved_in_source_detail(string lengthKind)
    {
        var result = new WikipediaImportResult { TaxonomicClass = "fish" };

        TrustedDatasetMerger.Apply(result, [Match("fishbase", lengthMm: 100m, lengthKind: lengthKind)]);

        var source = Assert.Single(result.FactSources);
        Assert.Equal(100m, result.LengthMmMax);
        Assert.Equal(lengthKind, source.Detail);
    }

    [Fact]
    public void Eol_can_fill_a_missing_minimum_below_a_trusted_dataset_maximum()
    {
        var result = new WikipediaImportResult { TaxonomicClass = "fish" };
        TrustedDatasetMerger.Apply(result, [Match("fishbase", lengthMm: 100m, lengthKind: "total")]);

        TraitMerger.FillMissing(result, new TraitData { LengthMmMin = 50m }, "EOL");
        TrustedDatasetMerger.AddEolSources(result, new HashSet<string>(["length"], StringComparer.OrdinalIgnoreCase));

        Assert.Equal(50m, result.LengthMmMin);
        Assert.Equal(100m, result.LengthMmMax);
        Assert.Equal("dataset", Assert.Single(result.FactSources).SourceKind);
    }

    [Fact]
    public void SeaLifeBase_can_supply_length_weight_and_lifespan_for_an_invertebrate()
    {
        var result = new WikipediaImportResult { TaxonomicClass = "invertebrate" };

        TrustedDatasetMerger.Apply(result,
        [
            Match("sealifebase", lengthMm: 650m, lengthKind: "total", massGrams: 6000m, massKind: "max",
                lifespanMonths: 864m, lifespanOrigin: "wild")
        ]);

        Assert.Equal(650m, result.LengthMmMax);
        Assert.Equal(6000m, result.WeightGramsMax);
        Assert.Equal(864m, result.LifespanMonthsMax);
        Assert.Equal(3, result.FactSources.Count);
        Assert.All(result.FactSources, source => Assert.Equal("sealifebase", source.DatasetKey));
    }

    [Fact]
    public void Merger_warns_when_a_dataset_value_does_not_overlap_wikipedia_range_and_carries_metadata()
    {
        var result = new WikipediaImportResult
        {
            TaxonomicClass = "mammal",
            LengthMmMin = 1000m,
            LengthMmMax = 1580m
        };
        var combine = Match("combine", lengthMm: 2000m, lengthKind: "head_body");
        combine.Label = "COMBINE";
        combine.SourceUrl = "https://example.test/combine";
        combine.LicenceName = "CC BY 4.0";
        combine.LicenceUrl = "https://example.test/licence";
        combine.Citation = "Example citation";
        combine.NonCommercialOnly = true;

        TrustedDatasetMerger.Apply(result, [combine]);

        Assert.Contains("Length: Wikipedia says 1000 - 1580, used COMBINE 2000", result.Warnings);
        var source = Assert.Single(result.FactSources);
        Assert.Equal("dataset", source.SourceKind);
        Assert.Equal("combine", source.DatasetKey);
        Assert.Equal("COMBINE", source.Label);
        Assert.Equal("https://example.test/combine", source.SourceUrl);
        Assert.Equal("CC BY 4.0", source.LicenceName);
        Assert.Equal("https://example.test/licence", source.LicenceUrl);
        Assert.Equal("Example citation", source.Citation);
        Assert.True(source.NonCommercialOnly);
    }

    [Fact]
    public void Wikipedia_values_and_sources_survive_when_no_trusted_row_has_a_valid_fact()
    {
        var result = new WikipediaImportResult
        {
            TaxonomicClass = "bird",
            SourceUrl = "https://en.wikipedia.org/wiki/Bird",
            LengthMmMin = 10m,
            LengthMmMax = 20m,
            WeightGramsMax = 4m
        };

        TrustedDatasetMerger.Apply(result,
        [
            Match("sealifebase", lengthMm: 99m, lengthKind: "width"),
            Match("avonet", massGrams: 0m),
            Match("anage", massGrams: -2m)
        ]);

        Assert.Equal(10m, result.LengthMmMin);
        Assert.Equal(20m, result.LengthMmMax);
        Assert.Equal(4m, result.WeightGramsMax);
        Assert.Equal(2, result.FactSources.Count);
        Assert.All(result.FactSources, source =>
        {
            Assert.Equal("wikipedia", source.SourceKind);
            Assert.Equal("https://en.wikipedia.org/wiki/Bird", source.SourceUrl);
        });
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void SeaLifeBase_width_is_ignored_as_length_while_its_valid_mass_is_used()
    {
        var result = new WikipediaImportResult
        {
            TaxonomicClass = "invertebrate",
            LengthMmMax = 14000m
        };

        TrustedDatasetMerger.Apply(result,
            [Match("sealifebase", lengthMm: 15000m, lengthKind: "width", massGrams: 13600m, massKind: "max")]);

        Assert.Equal(14000m, result.LengthMmMax);
        Assert.Equal(13600m, result.WeightGramsMax);
        Assert.Equal("wikipedia", result.FactSources.Single(source => source.Fact == "length").SourceKind);
        Assert.Equal("sealifebase", result.FactSources.Single(source => source.Fact == "weight").DatasetKey);
    }

    [Fact]
    public void Low_quality_anage_lifespan_is_used_only_as_a_last_fallback_with_a_warning()
    {
        var fallback = new WikipediaImportResult { TaxonomicClass = "mammal" };
        var fallbackDataset = TrustedDatasetMerger.Apply(fallback,
            [Match("anage", lifespanMonths: 120m, lifespanOrigin: "captivity", dataQuality: "Questionable")]);
        Assert.Null(fallback.LifespanMonthsMax);
        TrustedDatasetMerger.ApplyLowQualityAnAgeFallback(fallback, fallbackDataset);

        Assert.Equal(120m, fallback.LifespanMonthsMax);
        Assert.Equal("anage", Assert.Single(fallback.FactSources).DatasetKey);
        Assert.Contains(fallback.Warnings,
            warning => warning.Contains("AnAge data quality is low or questionable", StringComparison.Ordinal));

        var better = new WikipediaImportResult { TaxonomicClass = "mammal" };
        TrustedDatasetMerger.Apply(better,
        [
            Match("anage", lifespanMonths: 120m, dataQuality: "Low"),
            Match("combine", lifespanMonths: 240m, lifespanOrigin: "unknown")
        ]);
        Assert.Equal(240m, better.LifespanMonthsMax);
        Assert.Equal("combine", Assert.Single(better.FactSources).DatasetKey);
        Assert.DoesNotContain(better.Warnings,
            warning => warning.Contains("AnAge data quality", StringComparison.Ordinal));

        var wikipedia = new WikipediaImportResult
        {
            TaxonomicClass = "mammal",
            LifespanMonthsMin = 100m,
            LifespanMonthsMax = 150m
        };
        var skipped = TrustedDatasetMerger.Apply(wikipedia,
            [Match("anage", lifespanMonths: 120m, dataQuality: "Low")]);
        TrustedDatasetMerger.ApplyLowQualityAnAgeFallback(wikipedia, skipped);
        Assert.Equal(100m, wikipedia.LifespanMonthsMin);
        Assert.Equal(150m, wikipedia.LifespanMonthsMax);
        Assert.Equal("wikipedia", Assert.Single(wikipedia.FactSources).SourceKind);
        Assert.Empty(wikipedia.Warnings);

        var eol = new WikipediaImportResult { TaxonomicClass = "mammal" };
        var eolFallback = TrustedDatasetMerger.Apply(eol,
            [Match("anage", lifespanMonths: 120m, dataQuality: "Questionable")]);
        eol.LifespanMonthsMax = 96m;
        eol.FactSources.Add(new AnimalFactSource { Fact = "lifespan", SourceKind = "eol", Label = "EOL" });
        TrustedDatasetMerger.ApplyLowQualityAnAgeFallback(eol, eolFallback);
        Assert.Equal(96m, eol.LifespanMonthsMax);
        Assert.Equal("eol", Assert.Single(eol.FactSources).SourceKind);
    }

    [Fact]
    public void Eol_is_attributed_only_when_it_adds_a_fact_without_an_existing_source()
    {
        var result = new WikipediaImportResult
        {
            LengthMmMax = 300m,
            WeightGramsMax = 1000m,
            LifespanMonthsMax = 60m
        };

        TrustedDatasetMerger.AddEolSources(result, new HashSet<string>(["weight"], StringComparer.OrdinalIgnoreCase));

        Assert.Equal(new[] { "length", "lifespan" }, result.FactSources.Select(source => source.Fact).Order());
        Assert.All(result.FactSources, source => Assert.Equal("eol", source.SourceKind));
    }

    [Fact]
    public void Empty_dataset_results_keep_fact_sources_as_an_empty_list()
    {
        var result = new WikipediaImportResult();

        TrustedDatasetMerger.Apply(result, []);

        Assert.NotNull(result.FactSources);
        Assert.Empty(result.FactSources);
    }

    private static TraitDatasetMatch Match(string key, decimal? lengthMm = null, string? lengthKind = null,
        decimal? massGrams = null, string? massKind = null, decimal? lifespanMonths = null,
        string? lifespanOrigin = null, string? dataQuality = null)
    {
        return new TraitDatasetMatch
        {
            DatasetKey = key,
            Label = key.ToUpperInvariant(),
            LengthMm = lengthMm,
            LengthKind = lengthKind,
            MassGrams = massGrams,
            MassKind = massKind,
            LifespanMonths = lifespanMonths,
            LifespanOrigin = lifespanOrigin,
            DataQuality = dataQuality
        };
    }
}