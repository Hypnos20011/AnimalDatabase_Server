using System.Data;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using Dapper;

namespace AnimalDatabase.Api.Tests;

public class AnimalRepositoryMappingTests
{
    [Fact]
    public void Maps_canonical_measurement_request_fields_to_dapper_parameters()
    {
        var request = new CreateAnimalRequest
        {
            LengthMmMin = 12.34m,
            LengthMmMax = 56.78m,
            WingspanMmMin = 78.9m,
            WingspanMmMax = 123.45m,
            LegSpanMmMin = 245.67m,
            LegSpanMmMax = 300m,
            HeightMmMin = 9.01m,
            HeightMmMax = 10.02m,
            WeightGramsMin = 2m,
            WeightGramsMax = 136000000m,
            LifespanMonthsMin = 0.1m,
            LifespanMonthsMax = 99999.9m,
            IucnTaxonId = 22697583,
            DangerLevel = "Venomous",
            ActivityPattern = "Nocturnal",
            Skittishness = "High",
            HandlingOk = false,
            RangeKind = RangeKindCatalog.EndemicTo,
            HabitatTypes = ["ocean", "freshwater"],
            UnknownFacts = ["weight"]
        };

        var parameters = AnimalRepository.ToParameters(request);

        Assert.Equal(request.LengthMmMin, parameters.Get<decimal?>("LengthMmMin"));
        Assert.Equal(request.LengthMmMax, parameters.Get<decimal?>("LengthMmMax"));
        Assert.Equal(request.WingspanMmMin, parameters.Get<decimal?>("WingspanMmMin"));
        Assert.Equal(request.WingspanMmMax, parameters.Get<decimal?>("WingspanMmMax"));
        Assert.Equal(request.LegSpanMmMin, parameters.Get<decimal?>("LegSpanMmMin"));
        Assert.Equal(request.LegSpanMmMax, parameters.Get<decimal?>("LegSpanMmMax"));
        Assert.Equal(request.HeightMmMin, parameters.Get<decimal?>("HeightMmMin"));
        Assert.Equal(request.HeightMmMax, parameters.Get<decimal?>("HeightMmMax"));
        Assert.Equal(request.WeightGramsMin, parameters.Get<decimal?>("WeightGramsMin"));
        Assert.Equal(request.WeightGramsMax, parameters.Get<decimal?>("WeightGramsMax"));
        Assert.Equal(request.LifespanMonthsMin, parameters.Get<decimal?>("LifespanMonthsMin"));
        Assert.Equal(request.LifespanMonthsMax, parameters.Get<decimal?>("LifespanMonthsMax"));
        Assert.Equal(request.IucnTaxonId, parameters.Get<int?>("IucnTaxonId"));
        Assert.Equal(request.DangerLevel, parameters.Get<string?>("DangerLevel"));
        Assert.Equal(request.ActivityPattern, parameters.Get<string?>("ActivityPattern"));
        Assert.Equal(request.Skittishness, parameters.Get<string?>("Skittishness"));
        Assert.Equal(request.HandlingOk, parameters.Get<bool?>("HandlingOk"));
        Assert.Equal("endemic_to", parameters.Get<string?>("RangeKindStorage"));
        Assert.Equal("[\"weight\"]", parameters.Get<string?>("UnknownFactsJson"));
        Assert.DoesNotContain("HabitatType", parameters.ParameterNames);
        Assert.DoesNotContain("HabitatTypes", parameters.ParameterNames);
    }

    [Fact]
    public void Leg_span_parameters_are_null_when_the_request_omits_them()
    {
        var parameters = AnimalRepository.ToParameters(new CreateAnimalRequest());

        Assert.Null(parameters.Get<decimal?>("LegSpanMmMin"));
        Assert.Null(parameters.Get<decimal?>("LegSpanMmMax"));
        Assert.Null(parameters.Get<string?>("RangeKindStorage"));
        Assert.Null(parameters.Get<string?>("DangerLevel"));
        Assert.Null(parameters.Get<string?>("ActivityPattern"));
        Assert.Null(parameters.Get<string?>("Skittishness"));
        Assert.Null(parameters.Get<bool?>("HandlingOk"));
    }

    [Fact]
    public void Missing_range_kind_defaults_to_found_in_and_storage_tokens_map_back_to_json()
    {
        var parameters = AnimalRepository.ToParameters(new CreateAnimalRequest { RangeRegion = "Africa" });
        var animal = new Animal { RangeKindStorage = "endemic_to", RangeRegion = "Lord Howe Island" };

        Assert.Equal("found_in", parameters.Get<string?>("RangeKindStorage"));
        Assert.Equal(RangeKindCatalog.EndemicTo, animal.RangeKind);
        Assert.Equal(true, animal.IsEndemic);
        Assert.Equal("Lord Howe Island", animal.EndemicTo);
    }

    [Theory]
    [InlineData("found_in", RangeKindCatalog.FoundIn)]
    [InlineData("endemic_to", RangeKindCatalog.EndemicTo)]
    public void Stored_range_kind_tokens_map_to_json_values(string storageValue, string jsonValue)
    {
        var animal = new Animal { RangeKindStorage = storageValue };

        Assert.Equal(jsonValue, animal.RangeKind);
        Assert.Equal(storageValue, animal.RangeKindStorage);
    }

    [Fact]
    public void Habitat_type_rows_keep_the_requested_order()
    {
        var rows = AnimalRepository.BuildHabitatTypeRows(42, ["ocean", "freshwater", "wetland"]);

        Assert.Equal([0, 1, 2], rows.Select(row => row.SortOrder));
        Assert.All(rows, row => Assert.Equal(42, row.AnimalId));
        Assert.Equal(["ocean", "freshwater", "wetland"], rows.Select(row => row.HabitatType));
    }

    [Fact]
    public void Habitat_type_row_parser_maps_unsigned_tinyint_sort_order()
    {
        var table = new DataTable();
        table.Columns.Add("animal_id", typeof(int));
        table.Columns.Add("habitat_type", typeof(string));
        table.Columns.Add("sort_order", typeof(byte));
        table.Rows.Add(42, "ocean", (byte)0);
        table.Rows.Add(42, "freshwater", (byte)1);

        var matchNamesWithUnderscores = DefaultTypeMap.MatchNamesWithUnderscores;
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        try
        {
            using var reader = table.CreateDataReader();
            var parse = reader.GetRowParser<AnimalHabitatTypeRow>();
            var rows = new List<AnimalHabitatTypeRow>();
            while (reader.Read())
            {
                rows.Add(parse(reader));
            }

            Assert.Collection(rows,
                row =>
                {
                    Assert.Equal(42, row.AnimalId);
                    Assert.Equal("ocean", row.HabitatType);
                    Assert.Equal(0, row.SortOrder);
                },
                row =>
                {
                    Assert.Equal(42, row.AnimalId);
                    Assert.Equal("freshwater", row.HabitatType);
                    Assert.Equal(1, row.SortOrder);
                });
        }
        finally
        {
            DefaultTypeMap.MatchNamesWithUnderscores = matchNamesWithUnderscores;
        }
    }

    [Fact]
    public void Habitat_type_rows_are_grouped_by_animal_in_sort_order()
    {
        var animals = new[] { new Animal { Id = 1 }, new Animal { Id = 2 }, new Animal { Id = 3 } };
        AnimalHabitatTypeRow[] rows =
        [
            new() { AnimalId = 2, HabitatType = "freshwater", SortOrder = 1 },
            new() { AnimalId = 1, HabitatType = "forest", SortOrder = 2 },
            new() { AnimalId = 2, HabitatType = "ocean", SortOrder = 0 },
            new() { AnimalId = 1, HabitatType = "wetland", SortOrder = 1 }
        ];

        var grouped = AnimalRepository.GroupHabitatTypes(animals.Select(animal => animal.Id), rows);

        Assert.Equal(["wetland", "forest"], grouped[1]);
        Assert.Equal(["ocean", "freshwater"], grouped[2]);
        Assert.Empty(grouped[3]);
    }

    [Fact]
    public void Range_area_rows_are_grouped_in_sort_order_and_default_to_empty()
    {
        var rows = new[]
        {
            new AnimalRangeAreaRow { AnimalId = 2, Area = "asia", SortOrder = 1 },
            new AnimalRangeAreaRow { AnimalId = 1, Area = "africa", SortOrder = 0 },
            new AnimalRangeAreaRow { AnimalId = 2, Area = "oceania", SortOrder = 0 }
        };

        var grouped = AnimalRepository.GroupRangeAreas([1, 2, 3], rows);

        Assert.Equal(["africa"], grouped[1]);
        Assert.Equal(["oceania", "asia"], grouped[2]);
        Assert.Empty(grouped[3]);
    }

    [Fact]
    public void Range_area_row_builder_preserves_order()
    {
        var rows = AnimalRepository.BuildRangeAreaRows(9, ["north america", "south america"]);

        Assert.Equal([0, 1], rows.Select(row => row.SortOrder));
        Assert.Equal(["north america", "south america"], rows.Select(row => row.Area));
        Assert.All(rows, row => Assert.Equal(9, row.AnimalId));
    }

}