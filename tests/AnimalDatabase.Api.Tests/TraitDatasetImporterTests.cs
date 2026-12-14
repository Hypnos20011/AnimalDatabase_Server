using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Parquet;
using Parquet.Data;
using Parquet.Schema;
using TraitDatasetImporter;
using TraitDatasetImporter.Parsing;

namespace AnimalDatabase.Api.Tests;

public class TraitDatasetImporterTests
{
    [Fact]
    public async Task Reads_anage_values_and_maps_origin_quality_and_sample_size()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.File("anage.tsv");
        await File.WriteAllTextAsync(path,
            "Genus\tSpecies\tAdult weight (g)\tMaximum longevity (yrs)\tSpecimen origin\tData quality\tSample size\n" +
            "Panthera\tleo\t190000\t20\tCaptivity\tHigh\t12\n" +
            "Lutra\tlutra\t0\t0\tUnknown\tLow\t3\n");

        var rows = await ReadAll(TraitDatasetParsers.ReadAnAge(path));

        Assert.Equal(2, rows.Count);
        Assert.Equal("Panthera leo", rows[0].SourceName);
        Assert.Equal(190000m, rows[0].MassGrams);
        Assert.Equal("adult", rows[0].MassKind);
        Assert.Equal(240m, rows[0].LifespanMonths);
        Assert.Equal("captivity", rows[0].LifespanOrigin);
        Assert.Equal("High", rows[0].DataQuality);
        Assert.Equal("12", rows[0].SampleSize);
        Assert.Null(rows[1].MassGrams);
        Assert.Null(rows[1].LifespanMonths);
    }

    [Fact]
    public async Task Treats_anage_measurements_that_round_to_zero_as_missing()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.File("small-anage.tsv");
        await File.WriteAllTextAsync(path,
            "Genus\tSpecies\tAdult weight (g)\tMaximum longevity (yrs)\tSpecimen origin\tData quality\tSample size\n" +
            "Microtus\tminimus\t0.0004\t0.0001\tWild\tHigh\t1\n");

        var row = Assert.Single(await ReadAll(TraitDatasetParsers.ReadAnAge(path)));

        Assert.Null(row.MassGrams);
        Assert.Null(row.MassKind);
        Assert.Null(row.LifespanMonths);
        Assert.Null(row.LifespanOrigin);
    }

    [Fact]
    public async Task Reads_combine_canonical_units_and_leaves_activity_unset()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.File("combine.csv");
        await File.WriteAllTextAsync(path,
            "iucn2020_binomial,adult_body_length_mm,adult_mass_g,max_longevity_d,activity_cycle\n" +
            "Canis lupus,1234.5,23456.789,365.25,cathemeral\n");

        var rows = await ReadAll(TraitDatasetParsers.ReadCombine(path));

        var row = Assert.Single(rows);
        Assert.Equal(1234.5m, row.LengthMm);
        Assert.Equal("head_body", row.LengthKind);
        Assert.Equal(23456.789m, row.MassGrams);
        Assert.Equal("mean", row.MassKind);
        Assert.Equal(12m, row.LifespanMonths);
        Assert.Equal("unknown", row.LifespanOrigin);
        Assert.Null(row.ActivityPattern);
    }

    [Fact]
    public async Task Reads_both_avonet_sheets_and_preserves_birdlife_duplicates()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.File("avonet.xlsx");
        XlsxFixture.Write(path, new Dictionary<string, string[][]>
        {
            ["AVONET1_BirdLife"] =
            [
                ["Species1", "Mass", "Wing.Length"],
                ["Pica pica", "500", "250"],
                ["Corvus monedula", "220", "190"]
            ],
            ["AVONET2_eBird"] =
            [
                ["Species2", "Mass", "Wing.Length"],
                ["Pica_pica", "999", "300"],
                ["Corvus corax", "650", "400"]
            ],
            ["Raw Data"] = [["Species", "Mass"], ["Ignored bird", "100"]]
        });

        var rows = await ReadAll(TraitDatasetParsers.ReadAvonet(path));

        Assert.Equal(4, rows.Count);
        Assert.Equal("Pica pica", rows[0].SourceName);
        Assert.Equal(500m, rows[0].MassGrams);
        Assert.Equal("mean", rows[0].MassKind);
        Assert.Null(rows[0].LengthMm);
        Assert.Equal("Corvus corax", rows[3].SourceName);
        Assert.Equal(650m, rows[3].MassGrams);
    }

    [Fact]
    public async Task Avonet_import_prefers_birdlife_for_normalized_duplicate_keys()
    {
        using var directory = new TemporaryDirectory();
        var inputDir = directory.Subdirectory("input");
        var outputDir = directory.Subdirectory("output");
        XlsxFixture.Write(Path.Combine(inputDir, "AVONET Supplementary dataset 1.xlsx"),
            new Dictionary<string, string[][]>
            {
                ["AVONET1_BirdLife"] =
                [
                    ["Species1", "Mass"],
                    ["Pica pica", "500"],
                    ["Corvus monedula", "220"]
                ],
                ["AVONET2_eBird"] =
                [
                    ["Species2", "Mass"],
                    ["Pica_pica", "999"],
                    ["Corvus corax", "650"]
                ]
            });

        var exitCode = await ImportRunner.RunAsync(inputDir, outputDir, onlyDatasetKey: "avonet");
        var sql = await File.ReadAllTextAsync(Path.Combine(outputDir, "trusted_datasets_import.sql"));
        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(outputDir, "trusted_datasets_report.json")));
        var avonet = report.RootElement.GetProperty("datasets").EnumerateArray()
            .Single(dataset => dataset.GetProperty("datasetKey").GetString() == "avonet");

        Assert.Equal(0, exitCode);
        Assert.Equal(4, avonet.GetProperty("rowsRead").GetInt32());
        Assert.Equal(3, avonet.GetProperty("rowsWritten").GetInt32());
        Assert.Equal(1, avonet.GetProperty("skippedReasons").GetProperty("duplicate_name_key").GetInt32());
        Assert.Contains("('avonet', 'pica pica', 'Pica pica', NULL, NULL, NULL, 500, 'mean'", sql,
            StringComparison.Ordinal);
        Assert.DoesNotContain("('avonet', 'pica pica', 'Pica_pica'", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Dataset_licence_metadata_distinguishes_verified_and_unverified_sources()
    {
        var definitions = DatasetDefinitions.All.ToDictionary(dataset => dataset.Key, StringComparer.Ordinal);

        Assert.Equal("verified", definitions["anage"].LicenceStatus);
        Assert.Equal("https://genomics.senescence.info/legal.html", definitions["anage"].LicenceUrl);
        Assert.False(definitions["anage"].NonCommercialOnly);
        Assert.Contains("commercial use", definitions["anage"].Notes, StringComparison.OrdinalIgnoreCase);
        Assert.True(definitions["fishbase"].NonCommercialOnly);
        Assert.True(definitions["sealifebase"].NonCommercialOnly);
        foreach (var key in new[] { "combine", "avonet", "amphibio", "repttraits" })
        {
            Assert.Equal("unverified", definitions[key].LicenceStatus);
            Assert.Contains("confirmation", definitions[key].Notes, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Reads_amphibio_length_kinds_activity_flags_and_zero_values()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.File("amphibio.csv");
        await File.WriteAllTextAsync(path,
            "Species,Order,Body_size_mm,Body_mass_g,Longevity_max_y,Diu,Noc,Crepu\n" +
            "Rana temporaria,Anura,55,18.5,7,1,0,0\n" +
            "Salamandra salamandra,Caudata,210,40,12,0,0,1\n" +
            "Caecilia tentaculata,Gymnophiona,0,0,0,1,1,0\n" +
            "Ambystoma mexicanum,Caudata,230,0,15,0,0,0\n" +
            "Litoria caerulea,Anura,90,35,16,1,,\n" +
            "Rana arvalis,Anura,40,12,5,,,\n", Encoding.Latin1);

        var rows = await ReadAll(TraitDatasetParsers.ReadAmphiBio(path));

        Assert.Equal(6, rows.Count);
        Assert.Equal("snout_vent", rows[0].LengthKind);
        Assert.Equal("max", rows[0].MassKind);
        Assert.Equal(84m, rows[0].LifespanMonths);
        Assert.Equal("Diurnal", rows[0].ActivityPattern);
        Assert.Equal("total", rows[1].LengthKind);
        Assert.Equal("Crepuscular", rows[1].ActivityPattern);
        Assert.Null(rows[2].LengthMm);
        Assert.Null(rows[2].MassGrams);
        Assert.Null(rows[2].LifespanMonths);
        Assert.Null(rows[2].ActivityPattern);
        Assert.Null(rows[3].MassGrams);
        Assert.Null(rows[3].ActivityPattern);
        Assert.Equal("Diurnal", rows[4].ActivityPattern);
        Assert.Null(rows[5].ActivityPattern);
    }

    [Theory]
    [InlineData("fishbase")]
    [InlineData("sealifebase")]
    public async Task Treats_measurements_that_round_to_zero_as_missing(string datasetKey)
    {
        using var directory = new TemporaryDirectory();
        var path = directory.File($"{datasetKey}.parquet");
        await ParquetFixture.Write(path, ["Tiny"], ["values"], [123], [0.000001d], ["TL"], [0.0004d],
            [0.0001d]);

        var rows = await ReadAll(TraitDatasetParsers.ReadFishParquet(path, datasetKey));

        var row = Assert.Single(rows);
        Assert.Null(row.LengthMm);
        Assert.Null(row.LengthKind);
        Assert.Null(row.MassGrams);
        Assert.Null(row.MassKind);
        Assert.Null(row.LifespanMonths);
        Assert.Null(row.LifespanOrigin);
    }

    [Fact]
    public async Task Reads_repttraits_total_or_order_specific_fallback_length_and_clear_activity()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.File("repttraits.xlsx");
        XlsxFixture.Write(path, new Dictionary<string, string[][]>
        {
            ["Notes"] = [["Ignore", "This"]],
            ["Data"] =
            [
                ["Species", "Order", "Maximum Longevity (years)", "Maximum body mass (g)",
                    "Maximum total length (\"TL\", mm)",
                    "Maximum length (\"SVL\", mm)/straight carapace length for turtles (\"SCL\", mm)",
                    "Active time"],
                ["Crocodylus niloticus", "Crocodylia", "70", "1000000", "5000", "4000", "Diurnal"],
                ["Chelonia mydas", "Testudines", "80", "200000", "", "1200", "Cathemeral"],
                ["Iguana iguana", "Squamata", "20", "5000", "", "900", "Nocturnal"]
            ]
        });

        var rows = await ReadAll(TraitDatasetParsers.ReadReptTraits(path));

        Assert.Equal(3, rows.Count);
        Assert.Equal(5000m, rows[0].LengthMm);
        Assert.Equal("total", rows[0].LengthKind);
        Assert.Equal("max", rows[0].MassKind);
        Assert.Equal(840m, rows[0].LifespanMonths);
        Assert.Equal("Diurnal", rows[0].ActivityPattern);
        Assert.Equal(1200m, rows[1].LengthMm);
        Assert.Equal("carapace", rows[1].LengthKind);
        Assert.Null(rows[1].ActivityPattern);
        Assert.Equal("snout_vent", rows[2].LengthKind);
        Assert.Equal("Nocturnal", rows[2].ActivityPattern);
    }

    [Fact]
    public async Task Reads_fishbase_parquet_units_kinds_and_taxon_id()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.File("fishbase.parquet");
        await ParquetFixture.Write(path,
            ["Gadus", "Salmo"], ["morhua", "salar"], [123, 456],
            [100d, 70d], ["TL", "SL"], [500d, 250d], [10d, 5d]);

        var rows = await ReadAll(TraitDatasetParsers.ReadFishParquet(path, "fishbase"));

        Assert.Equal(2, rows.Count);
        Assert.Equal("Gadus morhua", rows[0].SourceName);
        Assert.Equal("123", rows[0].SourceTaxonId);
        Assert.Equal(1000m, rows[0].LengthMm);
        Assert.Equal("total", rows[0].LengthKind);
        Assert.Equal(500m, rows[0].MassGrams);
        Assert.Equal("max", rows[0].MassKind);
        Assert.Equal(120m, rows[0].LifespanMonths);
        Assert.Equal("wild", rows[0].LifespanOrigin);
        Assert.Equal("standard", rows[1].LengthKind);
    }

    [Fact]
    public async Task Treats_sealifebase_zero_weight_as_missing_and_preserves_unknown_length_code()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.File("sealifebase.parquet");
        await ParquetFixture.Write(path,
            ["Octopus", "Hydrolagus"], ["vulgaris", "colliei"], [789, 987],
            [10d, 20d], ["TL", "XX"], [0d, 1500d], [3d, 0d]);

        var rows = await ReadAll(TraitDatasetParsers.ReadFishParquet(path, "sealifebase"));

        Assert.Equal(2, rows.Count);
        Assert.Null(rows[0].MassGrams);
        Assert.Null(rows[0].MassKind);
        Assert.Equal(100m, rows[0].LengthMm);
        Assert.Equal("total", rows[0].LengthKind);
        Assert.Equal("xx", rows[1].LengthKind);
        Assert.Equal(1500m, rows[1].MassGrams);
        Assert.Null(rows[1].LifespanMonths);
    }

    [Fact]
    public async Task Writes_repeatable_transactional_sql_and_report_with_escaped_values_and_coverage()
    {
        using var directory = new TemporaryDirectory();
        var inputDir = directory.Subdirectory("input");
        var outputDir = directory.Subdirectory("output");
        await File.WriteAllTextAsync(Path.Combine(inputDir, "trait_data_reported.csv"),
            "iucn2020_binomial,adult_body_length_mm,adult_mass_g,max_longevity_d\n" +
            "\"Panthera O'Brien\\léo\",100,200,30.4375\n" +
            "Oneword,5,0,0\n" +
            "Homo sapiens,0,0,0\n");
        var animalsPath = directory.File("animals.json");
        await File.WriteAllTextAsync(animalsPath,
            "[{\"scientificName\":\"Panthera O'Brien\\\\léo\",\"taxonomicClass\":\"mammal\"}," +
            "{\"scientificName\":\"Homo sapiens\",\"taxonomicClass\":\"mammal\"}]");
        var fixedImportTime = new DateTimeOffset(2026, 12, 14, 21, 0, 0, TimeSpan.Zero);

        var firstRun = await ImportRunner.RunAsync(inputDir, outputDir, animalsPath, "combine", fixedImportTime);
        var sqlPath = Path.Combine(outputDir, "trusted_datasets_import.sql");
        var reportPath = Path.Combine(outputDir, "trusted_datasets_report.json");
        var firstSql = await File.ReadAllTextAsync(sqlPath);
        var firstReport = await File.ReadAllTextAsync(reportPath);
        var secondRun = await ImportRunner.RunAsync(inputDir, outputDir, animalsPath, "combine", fixedImportTime);
        var secondSql = await File.ReadAllTextAsync(sqlPath);
        var report = JsonDocument.Parse(firstReport);
        var combine = report.RootElement.GetProperty("datasets").EnumerateArray()
            .Single(dataset => dataset.GetProperty("datasetKey").GetString() == "combine");

        Assert.Equal(0, firstRun);
        Assert.Equal(0, secondRun);
        Assert.Equal(firstSql, secondSql);
        Assert.StartsWith("SET NAMES utf8mb4;", firstSql, StringComparison.Ordinal);
        Assert.True(firstSql.IndexOf("DELETE FROM `trait_dataset_species`", StringComparison.Ordinal) <
                    firstSql.IndexOf("INSERT INTO `trait_dataset_species`", StringComparison.Ordinal));
        Assert.Contains("START TRANSACTION;", firstSql, StringComparison.Ordinal);
        Assert.Contains("COMMIT;", firstSql, StringComparison.Ordinal);
        Assert.Contains("Panthera O''Brien\\\\léo", firstSql, StringComparison.Ordinal);
        Assert.Contains("panthera o''brien\\\\leo", firstSql, StringComparison.Ordinal);
        Assert.Equal(3, combine.GetProperty("rowsRead").GetInt32());
        Assert.Equal(1, combine.GetProperty("rowsWritten").GetInt32());
        Assert.Equal(2, combine.GetProperty("rowsSkipped").GetInt32());
        Assert.Equal(1, combine.GetProperty("skippedReasons").GetProperty("no_key").GetInt32());
        Assert.Equal(1, combine.GetProperty("skippedReasons").GetProperty("no_values").GetInt32());
        Assert.Equal(1, combine.GetProperty("rowsWithLength").GetInt32());
        Assert.Equal(1, combine.GetProperty("rowsWithMass").GetInt32());
        Assert.Equal(1, combine.GetProperty("rowsWithLifespan").GetInt32());
        var mammalCoverage = combine.GetProperty("animalsByClass").GetProperty("mammal");
        Assert.Equal(2, mammalCoverage.GetProperty("animalCount").GetInt32());
        Assert.Equal(1, mammalCoverage.GetProperty("rowsMatched").GetInt32());
        Assert.Equal(1, mammalCoverage.GetProperty("withLength").GetInt32());
        Assert.Equal(1, mammalCoverage.GetProperty("withMass").GetInt32());
        Assert.Equal(1, mammalCoverage.GetProperty("withLifespan").GetInt32());
    }

    private static async Task<List<ParsedTraitRow>> ReadAll(IAsyncEnumerable<ParsedTraitRow> rows)
    {
        var result = new List<ParsedTraitRow>();
        await foreach (var row in rows)
        {
            result.Add(row);
        }

        return result;
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), $"trait-dataset-test-{Guid.NewGuid():N}");

        public TemporaryDirectory()
        {
            Directory.CreateDirectory(Path);
        }

        public string File(string name) => System.IO.Path.Combine(Path, name);

        public string Subdirectory(string name)
        {
            var subdirectory = System.IO.Path.Combine(Path, name);
            Directory.CreateDirectory(subdirectory);
            return subdirectory;
        }

        public void Dispose()
        {
            Directory.Delete(Path, recursive: true);
        }
    }

    private static class XlsxFixture
    {
        private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
        private static readonly XNamespace ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";

        public static void Write(string path, IReadOnlyDictionary<string, string[][]> sheets)
        {
            using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
            AddXml(archive, "[Content_Types].xml", new XElement(ContentTypes + "Types",
                new XElement(ContentTypes + "Default", new XAttribute("Extension", "rels"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(ContentTypes + "Default", new XAttribute("Extension", "xml"),
                    new XAttribute("ContentType", "application/xml")),
                new XElement(ContentTypes + "Override", new XAttribute("PartName", "/xl/workbook.xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                sheets.Keys.Select((_, index) => new XElement(ContentTypes + "Override",
                    new XAttribute("PartName", $"/xl/worksheets/sheet{index + 1}.xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")))));
            AddXml(archive, "_rels/.rels", new XElement(PackageRelationships + "Relationships",
                new XElement(PackageRelationships + "Relationship",
                    new XAttribute("Id", "rId1"),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                    new XAttribute("Target", "xl/workbook.xml"))));
            AddXml(archive, "xl/workbook.xml", new XElement(Main + "workbook",
                new XAttribute(XNamespace.Xmlns + "r", OfficeRelationships),
                new XElement(Main + "sheets", sheets.Keys.Select((name, index) =>
                    new XElement(Main + "sheet",
                        new XAttribute("name", name),
                        new XAttribute("sheetId", index + 1),
                        new XAttribute(OfficeRelationships + "id", $"rId{index + 1}"))))));
            AddXml(archive, "xl/_rels/workbook.xml.rels", new XElement(PackageRelationships + "Relationships",
                sheets.Keys.Select((_, index) => new XElement(PackageRelationships + "Relationship",
                    new XAttribute("Id", $"rId{index + 1}"),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"),
                    new XAttribute("Target", $"worksheets/sheet{index + 1}.xml")))));

            var sheetIndex = 0;
            foreach (var sheet in sheets)
            {
                sheetIndex++;
                var rows = sheet.Value.Select((row, rowIndex) => new XElement(Main + "row",
                    new XAttribute("r", rowIndex + 1),
                    row.Select((value, columnIndex) => new XElement(Main + "c",
                        new XAttribute("r", CellReference(rowIndex + 1, columnIndex + 1)),
                        new XAttribute("t", "inlineStr"),
                        new XElement(Main + "is", new XElement(Main + "t", value))))));
                AddXml(archive, $"xl/worksheets/sheet{sheetIndex}.xml",
                    new XElement(Main + "worksheet", new XElement(Main + "sheetData", rows)));
            }
        }

        private static string CellReference(int row, int column)
        {
            var letters = string.Empty;
            while (column > 0)
            {
                column--;
                letters = (char)('A' + column % 26) + letters;
                column /= 26;
            }

            return $"{letters}{row}";
        }

        private static void AddXml(ZipArchive archive, string entryName, XElement element)
        {
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), element));
        }
    }

    private static class ParquetFixture
    {
        public static async Task Write(
            string path,
            string[] genera,
            string[] species,
            int[] taxonIds,
            double[] lengths,
            string[] lengthKinds,
            double[] masses,
            double[] lifespans)
        {
            var schema = new ParquetSchema(
                new DataField<string>("Genus"),
                new DataField<string>("Species"),
                new DataField<int>("SpecCode"),
                new DataField<double>("Length"),
                new DataField<string>("LTypeMaxM"),
                new DataField<double>("Weight"),
                new DataField<double>("LongevityWild"));
            await using var stream = System.IO.File.Create(path);
            await using var writer = await ParquetWriter.CreateAsync(schema, stream);
            using var rowGroup = writer.CreateRowGroup();
            await rowGroup.WriteAsync(schema.DataFields[0], genera);
            await rowGroup.WriteAsync(schema.DataFields[1], species);
            await rowGroup.WriteAsync<int>(schema.DataFields[2], taxonIds.AsMemory());
            await rowGroup.WriteAsync<double>(schema.DataFields[3], lengths.AsMemory());
            await rowGroup.WriteAsync(schema.DataFields[4], lengthKinds);
            await rowGroup.WriteAsync<double>(schema.DataFields[5], masses.AsMemory());
            await rowGroup.WriteAsync<double>(schema.DataFields[6], lifespans.AsMemory());
        }
    }
}