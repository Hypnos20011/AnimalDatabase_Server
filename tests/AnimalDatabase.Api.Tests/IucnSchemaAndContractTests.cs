using System.Text.Json;
using System.Text.RegularExpressions;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class IucnSchemaAndContractTests
{
    [Fact]
    public void Migration_adds_only_the_four_nullable_iucn_red_list_columns()
    {
        var path = Path.Combine(FindRepositoryRoot(), "Database", "iucn_red_list.sql");
        Assert.True(File.Exists(path), $"Migration file was not found at {path}.");
        var sql = File.ReadAllText(path);
        var columns = Regex.Matches(sql, @"ADD\s+COLUMN\s+IF\s+NOT\s+EXISTS\s+(\w+)\s+[^,;]+",
                RegexOptions.IgnoreCase)
            .Select(match => match.Groups[1].Value)
            .ToArray();

        Assert.Equal(["iucn_status_source", "iucn_assessment_id", "iucn_assessment_year", "iucn_red_list_version"],
            columns);
        Assert.Equal(4, Regex.Matches(sql, @"\bNULL\b", RegexOptions.IgnoreCase).Count);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(DROP|UPDATE|DELETE|INSERT)\b"), sql);
        Assert.DoesNotContain("--", sql);
        Assert.DoesNotContain("/*", sql);
        Assert.DoesNotContain("//", sql);
    }

    [Fact]
    public void Animal_select_and_update_sql_include_and_clear_red_list_provenance()
    {
        Assert.Contains("a.iucn_status_source", AnimalRepository.SelectAnimals);
        Assert.Contains("a.iucn_assessment_id", AnimalRepository.SelectAnimals);
        Assert.Contains("a.iucn_assessment_year", AnimalRepository.SelectAnimals);
        Assert.Contains("a.iucn_red_list_version", AnimalRepository.SelectAnimals);
        Assert.Contains("iucn_status <=> @IucnStatus", AnimalRepository.ClearIucnProvenanceSql);
        Assert.Contains("iucn_taxon_id <=> @IucnTaxonId", AnimalRepository.ClearIucnProvenanceSql);
        Assert.Contains("iucn_status_source = NULL", AnimalRepository.ClearIucnProvenanceSql);
        Assert.Contains("iucn_assessment_id = NULL", AnimalRepository.ClearIucnProvenanceSql);
        Assert.Contains("iucn_assessment_year = NULL", AnimalRepository.ClearIucnProvenanceSql);
        Assert.Contains("iucn_red_list_version = NULL", AnimalRepository.ClearIucnProvenanceSql);

        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Data", "AnimalRepository.cs"));
        var updateStart = source.IndexOf("public async Task<AnimalWriteResult> UpdateAsync", StringComparison.Ordinal);
        var clearCall = source.IndexOf("ClearIucnProvenanceSql", updateStart, StringComparison.Ordinal);
        var updateSql = source.IndexOf("UPDATE animals SET", clearCall, StringComparison.Ordinal);
        Assert.True(updateStart >= 0);
        Assert.True(clearCall > updateStart);
        Assert.True(updateSql > clearCall);
    }

    [Fact]
    public void Animal_update_preserves_habitat_when_the_request_omits_it()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Data", "AnimalRepository.cs"));

        Assert.Contains("habitat = COALESCE(@Habitat, habitat)", source);
    }

    [Fact]
    public void Animal_json_exposes_only_public_red_list_fields_and_computed_link()
    {
        var animal = new Animal
        {
            IucnStatus = "endangered",
            IucnTaxonId = 15951,
            IucnAssessmentId = 510003,
            IucnStatusSource = "iucn-red-list",
            IucnAssessmentYear = 2021,
            IucnRedListVersion = "2026-2"
        };

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(animal,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var json = document.RootElement;

        Assert.Equal("endangered", json.GetProperty("iucnStatus").GetString());
        Assert.Equal(15951, json.GetProperty("iucnTaxonId").GetInt32());
        Assert.Equal("iucn-red-list", json.GetProperty("iucnStatusSource").GetString());
        Assert.Equal(2021, json.GetProperty("iucnAssessmentYear").GetInt32());
        Assert.Equal("2026-2", json.GetProperty("iucnRedListVersion").GetString());
        Assert.Equal("https://www.iucnredlist.org/species/15951/510003",
            json.GetProperty("iucnAssessmentUrl").GetString());
        Assert.False(json.TryGetProperty("iucnAssessmentId", out _));
    }

    [Fact]
    public void Wikipedia_import_json_uses_camel_case_for_new_fields()
    {
        var result = new WikipediaImportResult
        {
            IucnStatusSource = "iucn-red-list",
            IucnAssessmentYear = 2021
        };

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(result,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));

        Assert.Equal("iucn-red-list", document.RootElement.GetProperty("iucnStatusSource").GetString());
        Assert.Equal(2021, document.RootElement.GetProperty("iucnAssessmentYear").GetInt32());
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AnimalDatabase.Api.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not find AnimalDatabase.Api.sln above the test output directory.");
    }
}