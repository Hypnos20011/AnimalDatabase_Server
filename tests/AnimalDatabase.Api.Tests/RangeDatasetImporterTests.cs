using System.Security.Cryptography;
using System.Text.Json;
using Parquet;
using Parquet.Data;
using Parquet.Schema;
using TraitDatasetImporter;

namespace AnimalDatabase.Api.Tests;

public class RangeDatasetImporterTests
{
    [Fact]
    public async Task Mdd_import_filters_extinct_domestic_and_uncertain_countries_and_reports_hashes()
    {
        using var directory = new TemporaryRangeDirectory();
        var inputDir = directory.Subdirectory("input");
        var outputDir = directory.Subdirectory("output");
        var inputPath = Path.Combine(inputDir, "MDD_v2.5_6904species.csv");
        await File.WriteAllTextAsync(inputPath,
            "sciName,extinct,domestic,countryDistribution\n" +
            "Panthera_tigris,0,0,\"India|Russian Federation|Unknown Island|Uncertain Country?\"\n" +
            "Panthera_tigris,0,0,India\n" +
            "Canis_lupus,1,0,\"United States\"\n" +
            "Canis_familiaris,0,1,China\n" +
            "Empty_species,0,0,\n");

        var exitCode = await ImportRunner.RunAsync(inputDir, outputDir, onlyDatasetKey: "mdd");
        var sql = await File.ReadAllTextAsync(Path.Combine(outputDir, "range_mdd.sql"));
        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(outputDir, "range_datasets_report.json")));
        var mdd = report.RootElement.GetProperty("datasets").EnumerateArray()
            .Single(dataset => dataset.GetProperty("datasetKey").GetString() == "mdd");

        Assert.Equal(0, exitCode);
        Assert.Equal("imported", mdd.GetProperty("status").GetString());
        Assert.Equal(5, mdd.GetProperty("rowsRead").GetInt32());
        Assert.Equal(3, mdd.GetProperty("rowsWritten").GetInt32());
        Assert.Equal(1, mdd.GetProperty("speciesWritten").GetInt32());
        Assert.Equal(5, mdd.GetProperty("rowsSkipped").GetInt32());
        Assert.Equal(1, mdd.GetProperty("skippedReasons").GetProperty("extinct").GetInt32());
        Assert.Equal(1, mdd.GetProperty("skippedReasons").GetProperty("domestic").GetInt32());
        Assert.Equal(1, mdd.GetProperty("skippedReasons").GetProperty("uncertain_country_name").GetInt32());
        Assert.Equal(1, mdd.GetProperty("unresolvedCountryNameCount").GetInt32());
        Assert.Equal("Unknown Island", Assert.Single(mdd.GetProperty("unresolvedCountryNames").EnumerateArray())
            .GetString());
        Assert.Equal(64, mdd.GetProperty("inputSha256").GetString()!.Length);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(inputPath))).ToLowerInvariant(),
            mdd.GetProperty("inputFileDetails")[0].GetProperty("sha256").GetString());
        Assert.Contains("DELETE FROM `range_dataset_countries` WHERE `dataset_key` = 'mdd'", sql,
            StringComparison.Ordinal);
        Assert.Contains("'panthera tigris', 'India', 'IN'", sql, StringComparison.Ordinal);
        Assert.Contains("'panthera tigris', 'Russia', 'RU'", sql, StringComparison.Ordinal);
        Assert.Contains("'panthera tigris', 'Unknown Island', NULL", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("Uncertain Country", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("animal_range_countries", sql, StringComparison.Ordinal);
        Assert.Contains("`row_count`", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fishbase_import_keeps_only_native_or_endemic_present_rows_and_maps_country_codes()
    {
        using var directory = new TemporaryRangeDirectory();
        var inputDir = directory.Subdirectory("input");
        var outputDir = directory.Subdirectory("output");
        await WriteFishSpeciesAsync(Path.Combine(inputDir, "fishbase_species.parquet"));
        await WriteFishCountriesAsync(Path.Combine(inputDir, "fishbase_country.parquet"));
        await WriteCountReferencesAsync(Path.Combine(inputDir, "fishbase_countref.parquet"));

        var exitCode = await ImportRunner.RunAsync(inputDir, outputDir, onlyDatasetKey: "fishbase_range");
        var sql = await File.ReadAllTextAsync(Path.Combine(outputDir, "range_fishbase_range.sql"));
        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(outputDir, "range_datasets_report.json")));
        var dataset = report.RootElement.GetProperty("datasets").EnumerateArray()
            .Single(item => item.GetProperty("datasetKey").GetString() == "fishbase_range");

        Assert.Equal(0, exitCode);
        Assert.Equal(7, dataset.GetProperty("rowsRead").GetInt32());
        Assert.Equal(2, dataset.GetProperty("rowsWritten").GetInt32());
        Assert.Equal(2, dataset.GetProperty("speciesRowsRead").GetInt32());
        Assert.Equal(3, dataset.GetProperty("countryReferenceRowsRead").GetInt32());
        Assert.Equal(5, dataset.GetProperty("rowsSkipped").GetInt32());
        Assert.Equal(1, dataset.GetProperty("skippedReasons").GetProperty("not_native_or_endemic").GetInt32());
        Assert.Equal(1, dataset.GetProperty("skippedReasons").GetProperty("not_present").GetInt32());
        Assert.Equal(1, dataset.GetProperty("skippedReasons").GetProperty("country_reference_not_found").GetInt32());
        Assert.Equal(1, dataset.GetProperty("skippedReasons").GetProperty("duplicate_country_for_species").GetInt32());
        Assert.Equal(1, dataset.GetProperty("skippedReasons").GetProperty("species_not_found").GetInt32());
        Assert.Contains("'fishbase_range', 'canis lupus', 'Uganda', 'UG'", sql, StringComparison.Ordinal);
        Assert.Contains("'fishbase_range', 'canis lupus', 'Tanzania', 'TZ'", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("United States", sql, StringComparison.Ordinal);
        Assert.Equal("CC BY-NC 4.0", dataset.GetProperty("licenceName").GetString());
        Assert.True(dataset.GetProperty("nonCommercialOnly").GetBoolean());
    }

    private static async Task WriteFishSpeciesAsync(string path)
    {
        var schema = new ParquetSchema(new DataField<string>("Genus"), new DataField<string>("Species"),
            new DataField<string>("SpecCode"));
        await using var stream = File.Create(path);
        await using var writer = await ParquetWriter.CreateAsync(schema, stream);
        using var rowGroup = writer.CreateRowGroup();
        await rowGroup.WriteAsync(schema.DataFields[0], ["Canis", "Panthera"]);
        await rowGroup.WriteAsync(schema.DataFields[1], ["lupus", "leo"]);
        await rowGroup.WriteAsync(schema.DataFields[2], ["100", "200"]);
    }

    private static async Task WriteFishCountriesAsync(string path)
    {
        var schema = new ParquetSchema(new DataField<string>("SpecCode"), new DataField<string>("C_Code"),
            new DataField<string>("Status"), new DataField<string>("CurrentPresence"));
        await using var stream = File.Create(path);
        await using var writer = await ParquetWriter.CreateAsync(schema, stream);
        using var rowGroup = writer.CreateRowGroup();
        await rowGroup.WriteAsync(schema.DataFields[0], ["100", "100", "100", "100", "100", "100", "999"]);
        await rowGroup.WriteAsync(schema.DataFields[1], ["1", "2", "3", "3", "99", "1", "1"]);
        await rowGroup.WriteAsync(schema.DataFields[2], ["Native", "Endemic", "Introduced", "Native", "Native", "native", "Native"]);
        await rowGroup.WriteAsync(schema.DataFields[3], ["Present", "present", "Present", "Possible", "Present", "Present", "Present"]);
    }

    private static async Task WriteCountReferencesAsync(string path)
    {
        var schema = new ParquetSchema(new DataField<string>("C_Code"), new DataField<string>("PAESE"),
            new DataField<string>("ISO2Alpha"));
        await using var stream = File.Create(path);
        await using var writer = await ParquetWriter.CreateAsync(schema, stream);
        using var rowGroup = writer.CreateRowGroup();
        await rowGroup.WriteAsync(schema.DataFields[0], ["1", "2", "3"]);
        await rowGroup.WriteAsync(schema.DataFields[1], ["Uganda", "Tanzania", "United States"]);
        await rowGroup.WriteAsync(schema.DataFields[2], ["UG", "TZ", "US"]);
    }

    private sealed class TemporaryRangeDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        public TemporaryRangeDirectory()
        {
            Directory.CreateDirectory(Path);
        }

        public string Subdirectory(string name)
        {
            var subdirectory = System.IO.Path.Combine(Path, name);
            Directory.CreateDirectory(subdirectory);
            return subdirectory;
        }

        public void Dispose()
        {
            Directory.Delete(Path, true);
        }
    }
}