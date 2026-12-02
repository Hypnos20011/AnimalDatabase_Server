using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;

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
            HeightMmMin = 9.01m,
            HeightMmMax = 10.02m,
            WeightGramsMin = 2m,
            WeightGramsMax = 136000000m,
            LifespanMonthsMin = 0.1m,
            LifespanMonthsMax = 99999.9m,
            IucnTaxonId = 22697583,
            HabitatTypes = ["ocean", "freshwater"]
        };

        var parameters = AnimalRepository.ToParameters(request);

        Assert.Equal(request.LengthMmMin, parameters.Get<decimal?>("LengthMmMin"));
        Assert.Equal(request.LengthMmMax, parameters.Get<decimal?>("LengthMmMax"));
        Assert.Equal(request.WingspanMmMin, parameters.Get<decimal?>("WingspanMmMin"));
        Assert.Equal(request.WingspanMmMax, parameters.Get<decimal?>("WingspanMmMax"));
        Assert.Equal(request.HeightMmMin, parameters.Get<decimal?>("HeightMmMin"));
        Assert.Equal(request.HeightMmMax, parameters.Get<decimal?>("HeightMmMax"));
        Assert.Equal(request.WeightGramsMin, parameters.Get<decimal?>("WeightGramsMin"));
        Assert.Equal(request.WeightGramsMax, parameters.Get<decimal?>("WeightGramsMax"));
        Assert.Equal(request.LifespanMonthsMin, parameters.Get<decimal?>("LifespanMonthsMin"));
        Assert.Equal(request.LifespanMonthsMax, parameters.Get<decimal?>("LifespanMonthsMax"));
        Assert.Equal(request.IucnTaxonId, parameters.Get<int?>("IucnTaxonId"));
        Assert.DoesNotContain("HabitatType", parameters.ParameterNames);
        Assert.DoesNotContain("HabitatTypes", parameters.ParameterNames);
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
    public void Habitat_type_rows_are_grouped_by_animal_in_sort_order()
    {
        var animals = new[] { new Animal { Id = 1 }, new Animal { Id = 2 }, new Animal { Id = 3 } };
        AnimalHabitatTypeRow[] rows =
        [
            new(2, "freshwater", 1),
            new(1, "forest", 2),
            new(2, "ocean", 0),
            new(1, "wetland", 1)
        ];

        var grouped = AnimalRepository.GroupHabitatTypes(animals.Select(animal => animal.Id), rows);

        Assert.Equal(["wetland", "forest"], grouped[1]);
        Assert.Equal(["ocean", "freshwater"], grouped[2]);
        Assert.Empty(grouped[3]);
    }
}