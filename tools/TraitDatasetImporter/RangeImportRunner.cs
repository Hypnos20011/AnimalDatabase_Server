using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;
using Microsoft.VisualBasic.FileIO;
using Parquet;
using Parquet.Data;
using Parquet.Schema;
using TraitDatasetImporter.Parsing;

namespace TraitDatasetImporter;

internal static class RangeImportRunner
{
    private const int InsertBatchSize = 500;
    private const string MddFileName = "MDD_v2.5_6904species.csv";
    private static readonly RangeDatasetDefinition[] Definitions =
    [
        new(
            "mdd",
            "MDD",
            "Version 2.5 (2026-07-28)",
            "https://zenodo.org/records/21654811",
            "https://zenodo.org/api/records/21654811/files/MDD_v2.5_6904species.csv/content",
            "Mammal Diversity Database. (2026). Mammal Diversity Database (Version 2.5) [Data set]. Zenodo. https://doi.org/10.5281/zenodo.21654811",
            "CC BY 4.0",
            "https://creativecommons.org/licenses/by/4.0/",
            "verified",
            false,
            "Only extant, non-domestic taxa are included; countryDistribution values are retained as country-level suggestions."),
        new(
            "fishbase_range",
            "FishBase",
            "Snapshot v26.06",
            "https://source.coop/cboettig/fishbase",
            "https://s3.us-west-2.amazonaws.com/us-west-2.opendata.source.coop/cboettig/fishbase/fb/v26.06/parquet/",
            "Froese and Pauly (editors), FishBase, www.fishbase.org; snapshot curated by Carl Boettiger, source.coop.",
            "CC BY-NC 4.0",
            "https://creativecommons.org/licenses/by-nc/4.0/",
            "verified",
            true,
            "Only Status=Native or Endemic and CurrentPresence=Present records are included; commercial use requires permission from the FishBase team."),
        new(
            "sealifebase_range",
            "SeaLifeBase",
            "Snapshot v26.06",
            "https://source.coop/cboettig/fishbase",
            "https://s3.us-west-2.amazonaws.com/us-west-2.opendata.source.coop/cboettig/fishbase/slb/v26.06/parquet/",
            "Palomares and Pauly (editors), SeaLifeBase, www.sealifebase.org; snapshot curated by Carl Boettiger, source.coop.",
            "CC BY-NC 4.0",
            "https://creativecommons.org/licenses/by-nc/4.0/",
            "verified",
            true,
            "Only Status=Native or Endemic and CurrentPresence=Present records are included; commercial use requires permission from the FishBase team.")
    ];

    public static bool IsRangeDatasetKey(string? datasetKey) =>
        datasetKey is not null && Definitions.Any(definition =>
            definition.Key.Equals(datasetKey, StringComparison.OrdinalIgnoreCase));

    public static async Task<RangeImportRunResult> RunAsync(string rangeInputDir, string traitInputDir,
        string outputDir, IReadOnlyList<ImportRunner.AnimalSummary> animals, DateTimeOffset importedAt,
        string? onlyDatasetKey, Action<string>? writeLine, Action<string>? writeError,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(outputDir);
        var fullOutputDir = Path.GetFullPath(outputDir);
        var report = new RangeImportReport { ImportedAt = importedAt, Datasets = [], SqlFiles = new() };
        var importedSqlFiles = new List<string>();
        var allMatchedNameKeys = new HashSet<string>(StringComparer.Ordinal);
        var failed = false;

        foreach (var definition in Definitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (onlyDatasetKey is not null && !definition.Key.Equals(onlyDatasetKey, StringComparison.OrdinalIgnoreCase))
            {
                report.Datasets.Add(new RangeDatasetImportReport
                {
                    DatasetKey = definition.Key,
                    DisplayName = definition.DisplayName,
                    Status = "not_selected"
                });
                continue;
            }
            var inputPaths = ResolveInputFiles(definition.Key, rangeInputDir, traitInputDir);
            if (inputPaths.Any(item => item.Path is null))
            {
                var missing = inputPaths.Where(item => item.Path is null).Select(item => item.FileName).ToArray();
                var message = $"Missing range input file(s) for '{definition.Key}': {string.Join(", ", missing)}; skipping.";
                writeLine?.Invoke(message);
                report.Datasets.Add(new RangeDatasetImportReport
                {
                    DatasetKey = definition.Key,
                    DisplayName = definition.DisplayName,
                    Status = "missing",
                    InputFiles = inputPaths.Where(item => item.Path is not null).Select(item => item.FileName).ToList(),
                    Message = message
                });
                continue;
            }

            try
            {
                var datasetReport = definition.Key == "mdd"
                    ? await ImportMddAsync(definition, inputPaths, fullOutputDir, animals, importedAt,
                        cancellationToken)
                    : await ImportFishAsync(definition, inputPaths, fullOutputDir, animals, importedAt,
                        cancellationToken);
                report.Datasets.Add(datasetReport);
                importedSqlFiles.Add(datasetReport.SqlFile!);
                allMatchedNameKeys.UnionWith(datasetReport.MatchedNameKeys);
                writeLine?.Invoke(
                    $"Imported {datasetReport.RowsWritten} range rows for '{definition.Key}' from {datasetReport.InputFiles.Count} input file(s).");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failed = true;
                var message = exception.Message;
                writeError?.Invoke($"Range dataset '{definition.Key}' failed: {message}");
                report.Datasets.Add(new RangeDatasetImportReport
                {
                    DatasetKey = definition.Key,
                    DisplayName = definition.DisplayName,
                    Status = "failed",
                    InputFiles = inputPaths.Where(item => item.Path is not null).Select(item => item.FileName).ToList(),
                    Message = message
                });
            }
        }

        report.AnimalsByClass = CalculateCoverage(animals, allMatchedNameKeys);
        var combinedPath = Path.Combine(fullOutputDir, "range_datasets_import.sql");
        await using (var stream = new FileStream(combinedPath, FileMode.Create, FileAccess.Write, FileShare.None))
        await using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
        {
            await writer.WriteLineAsync("SET NAMES utf8mb4;");
            foreach (var fileName in importedSqlFiles)
            {
                await using var input = new FileStream(Path.Combine(fullOutputDir, fileName), FileMode.Open,
                    FileAccess.Read, FileShare.Read);
                using var reader = new StreamReader(input, Encoding.UTF8);
                var buffer = new char[8192];
                int charactersRead;
                while ((charactersRead = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
                {
                    await writer.WriteAsync(buffer.AsMemory(0, charactersRead), cancellationToken);
                }
            }
        }

        report.SqlFiles["combined"] = await GetSqlFileInfoAsync(combinedPath, cancellationToken);
        foreach (var datasetReport in report.Datasets.Where(dataset => dataset.SqlFile is not null))
        {
            report.SqlFiles[datasetReport.DatasetKey] = datasetReport.SqlFileInfo!;
        }

        var reportPath = Path.Combine(fullOutputDir, "range_datasets_report.json");
        await File.WriteAllTextAsync(reportPath,
            JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = true
            }), new UTF8Encoding(false), cancellationToken);
        writeLine?.Invoke($"Wrote range SQL to {combinedPath}.");
        writeLine?.Invoke($"Wrote range report to {reportPath}.");
        return new RangeImportRunResult(failed);
    }

    private static async Task<RangeDatasetImportReport> ImportMddAsync(RangeDatasetDefinition definition,
        IReadOnlyList<ResolvedRangeInput> inputPaths, string outputDir,
        IReadOnlyList<ImportRunner.AnimalSummary> animals, DateTimeOffset importedAt,
        CancellationToken cancellationToken)
    {
        var report = CreateDatasetReport(definition, inputPaths);
        var unresolvedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await PrepareDatasetReportAsync(definition, report, inputPaths, cancellationToken);
        var sqlPath = Path.Combine(outputDir, $"range_{definition.Key}.sql");
        await using var sqlWriter = await RangeDatasetSqlWriter.CreateAsync(sqlPath + ".partial", definition.Key,
            cancellationToken);
        var path = inputPaths[0].Path!;
        using var parser = new TextFieldParser(path, Encoding.UTF8, true)
        {
            HasFieldsEnclosedInQuotes = true,
            TextFieldType = FieldType.Delimited
        };
        parser.SetDelimiters(",");
        var headers = parser.ReadFields() ?? throw new InvalidDataException("MDD CSV header row is missing.");
        var columns = new CsvColumnMap(headers);
        var nameIndex = columns.RequireAny("sciName", "scientificName", "scientific_name");
        var extinctIndex = columns.RequireAny("extinct", "isExtinct");
        var domesticIndex = columns.RequireAny("domestic", "isDomestic");
        var countryIndex = columns.RequireAny("countryDistribution", "country_distribution");

        while (!parser.EndOfData)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fields = parser.ReadFields();
            if (fields is null)
            {
                continue;
            }

            report.RowsRead++;
            if (IsTrue(Cell(fields, extinctIndex)))
            {
                Increment(report.SkippedReasons, "extinct");
                continue;
            }

            if (IsTrue(Cell(fields, domesticIndex)))
            {
                Increment(report.SkippedReasons, "domestic");
                continue;
            }

            var sourceName = Cell(fields, nameIndex)?.Replace('_', ' ');
            var nameKey = ScientificNameKey.Create(sourceName);
            if (nameKey is null)
            {
                Increment(report.SkippedReasons, "invalid_species_name");
                continue;
            }

            var distribution = Cell(fields, countryIndex);
            var rawNames = SplitCountryNames(distribution);
            if (rawNames.Count == 0)
            {
                Increment(report.SkippedReasons, "missing_country_distribution");
                continue;
            }

            var names = rawNames.Where(name => !name.Contains('?', StringComparison.Ordinal)).ToArray();
            foreach (var _ in rawNames.Except(names, StringComparer.OrdinalIgnoreCase))
            {
                Increment(report.SkippedReasons, "uncertain_country_name");
            }

            foreach (var countryName in names)
            {
                await AddCountryAsync(report, sqlWriter, unresolvedNames, nameKey, countryName, null,
                    cancellationToken);
            }
        }

        report.RowsSkipped = report.SkippedReasons.Values.Sum();
        AddUnresolvedWarning(report, unresolvedNames);
        return await CompleteDatasetSqlAsync(definition, report, sqlWriter, animals, sqlPath, importedAt,
            cancellationToken);
    }

    private static async Task<RangeDatasetImportReport> ImportFishAsync(RangeDatasetDefinition definition,
        IReadOnlyList<ResolvedRangeInput> inputPaths, string outputDir,
        IReadOnlyList<ImportRunner.AnimalSummary> animals, DateTimeOffset importedAt,
        CancellationToken cancellationToken)
    {
        var report = CreateDatasetReport(definition, inputPaths);
        await PrepareDatasetReportAsync(definition, report, inputPaths, cancellationToken);
        var sqlPath = Path.Combine(outputDir, $"range_{definition.Key}.sql");
        await using var sqlWriter = await RangeDatasetSqlWriter.CreateAsync(sqlPath + ".partial", definition.Key,
            cancellationToken);
        var speciesPath = inputPaths.Single(item => item.Role == "species").Path!;
        var countryPath = inputPaths.Single(item => item.Role == "country").Path!;
        var countrefPath = inputPaths.Single(item => item.Role == "countref").Path!;
        var species = await ReadFishSpeciesAsync(speciesPath, report, cancellationToken);
        var countryReferences = await ReadCountryReferencesAsync(countrefPath, report, cancellationToken);
        var unresolvedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await using (var stream = File.OpenRead(countryPath))
        await using (var parquet = await ParquetReader.CreateAsync(stream))
        {
            var fields = parquet.Schema.GetDataFields().ToDictionary(field => field.Name, StringComparer.OrdinalIgnoreCase);
            var specCodeField = RequireField(fields, "SpecCode", "SpecCode");
            var countryCodeField = RequireField(fields, "C_Code", "C_Code", "CountryCode");
            var statusField = RequireField(fields, "Status", "Status");
            var presenceField = RequireField(fields, "CurrentPresence", "CurrentPresence", "Presence");

            for (var groupIndex = 0; groupIndex < parquet.RowGroupCount; groupIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var rowGroup = parquet.OpenRowGroupReader(groupIndex);
                var specCodes = await ReadParquetColumnAsync(rowGroup, specCodeField);
                var countryCodes = await ReadParquetColumnAsync(rowGroup, countryCodeField);
                var statuses = await ReadParquetColumnAsync(rowGroup, statusField);
                var presences = await ReadParquetColumnAsync(rowGroup, presenceField);
                for (var rowIndex = 0; rowIndex < rowGroup.RowCount; rowIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    report.RowsRead++;
                    var status = ValueAt(statuses, rowIndex);
                    if (!IsNativeOrEndemic(status))
                    {
                        Increment(report.SkippedReasons, "not_native_or_endemic");
                        continue;
                    }

                    if (!string.Equals(ValueAt(presences, rowIndex), "present", StringComparison.OrdinalIgnoreCase))
                    {
                        Increment(report.SkippedReasons, "not_present");
                        continue;
                    }

                    var specCode = ValueAt(specCodes, rowIndex);
                    if (specCode is null || !species.TryGetValue(specCode, out var speciesRow))
                    {
                        Increment(report.SkippedReasons, "species_not_found");
                        continue;
                    }

                    var fishCountryCode = ValueAt(countryCodes, rowIndex);
                    if (fishCountryCode is null || !countryReferences.TryGetValue(fishCountryCode, out var country))
                    {
                        Increment(report.SkippedReasons, "country_reference_not_found");
                        continue;
                    }

                    await AddCountryAsync(report, sqlWriter, unresolvedNames, speciesRow.NameKey,
                        country.CountryName, country.CountryCode, cancellationToken);
                }
            }
        }

        report.RowsSkipped = report.SkippedReasons.Values.Sum();
        AddUnresolvedWarning(report, unresolvedNames);
        return await CompleteDatasetSqlAsync(definition, report, sqlWriter, animals, sqlPath, importedAt,
            cancellationToken);
    }

    private static async Task<Dictionary<string, FishSpecies>> ReadFishSpeciesAsync(string path,
        RangeDatasetImportReport report, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, FishSpecies>(StringComparer.OrdinalIgnoreCase);
        var sourceRowCount = 0;
        await using var stream = File.OpenRead(path);
        await using var parquet = await ParquetReader.CreateAsync(stream);
        var fields = parquet.Schema.GetDataFields().ToDictionary(field => field.Name, StringComparer.OrdinalIgnoreCase);
        var specCodeField = RequireField(fields, "SpecCode", "SpecCode");
        var genusField = RequireField(fields, "Genus", "Genus");
        var speciesField = RequireField(fields, "Species", "Species");
        for (var groupIndex = 0; groupIndex < parquet.RowGroupCount; groupIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var rowGroup = parquet.OpenRowGroupReader(groupIndex);
            var specCodes = await ReadParquetColumnAsync(rowGroup, specCodeField);
            var genera = await ReadParquetColumnAsync(rowGroup, genusField);
            var speciesNames = await ReadParquetColumnAsync(rowGroup, speciesField);
            for (var rowIndex = 0; rowIndex < rowGroup.RowCount; rowIndex++)
            {
                sourceRowCount++;
                var specCode = ValueAt(specCodes, rowIndex);
                var genus = ValueAt(genera, rowIndex);
                var speciesName = ValueAt(speciesNames, rowIndex);
                if (specCode is null || genus is null || speciesName is null)
                {
                    continue;
                }

                var sourceName = $"{genus} {speciesName}";
                if (ScientificNameKey.Create(sourceName) is not { } nameKey)
                {
                    continue;
                }

                result.TryAdd(specCode, new FishSpecies(nameKey));
            }
        }

        report.SpeciesRowsRead = sourceRowCount;
        return result;
    }

    private static async Task<Dictionary<string, RangeDatasetCountry>> ReadCountryReferencesAsync(string path,
        RangeDatasetImportReport report, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, RangeDatasetCountry>(StringComparer.OrdinalIgnoreCase);
        var sourceRowCount = 0;
        await using var stream = File.OpenRead(path);
        await using var parquet = await ParquetReader.CreateAsync(stream);
        var fields = parquet.Schema.GetDataFields().ToDictionary(field => field.Name, StringComparer.OrdinalIgnoreCase);
        var codeField = RequireField(fields, "C_Code", "C_Code", "CountryCode");
        var nameField = RequireField(fields, "PAESE", "PAESE", "Country", "CountryName", "Name");
        var iso2Field = TryRequireField(fields, "ISO2Alpha", "ISO2Alpha", "ISO2", "ISO2Code");
        for (var groupIndex = 0; groupIndex < parquet.RowGroupCount; groupIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var rowGroup = parquet.OpenRowGroupReader(groupIndex);
            var codes = await ReadParquetColumnAsync(rowGroup, codeField);
            var names = await ReadParquetColumnAsync(rowGroup, nameField);
            var iso2Codes = iso2Field is null ? null : await ReadParquetColumnAsync(rowGroup, iso2Field);
            for (var rowIndex = 0; rowIndex < rowGroup.RowCount; rowIndex++)
            {
                sourceRowCount++;
                var code = ValueAt(codes, rowIndex);
                var name = ValueAt(names, rowIndex);
                if (code is null || name is null)
                {
                    continue;
                }

                var iso2 = iso2Codes is null ? null : ValueAt(iso2Codes, rowIndex);
                if (RangeCountryCatalog.TryResolve(iso2, name, out var catalogCountry))
                {
                    result.TryAdd(code, new RangeDatasetCountry(catalogCountry.Name, catalogCountry.Code));
                }
                else
                {
                    result.TryAdd(code, new RangeDatasetCountry(NormalizeCountryName(name), null));
                }
            }
        }

        report.CountryReferenceRowsRead = sourceRowCount;
        return result;
    }

    private static async Task PrepareDatasetReportAsync(RangeDatasetDefinition definition,
        RangeDatasetImportReport report, IReadOnlyList<ResolvedRangeInput> inputPaths,
        CancellationToken cancellationToken)
    {
        var inputFileInfos = new List<RangeInputFileInfo>();
        foreach (var input in inputPaths)
        {
            var inputPath = input.Path!;
            var fileInfo = new FileInfo(inputPath);
            inputFileInfos.Add(new RangeInputFileInfo
            {
                FileName = Path.GetFileName(inputPath),
                SizeBytes = fileInfo.Length,
                Sha256 = await ComputeSha256Async(inputPath, cancellationToken)
            });
        }

        report.InputFileDetails = inputFileInfos;
        report.InputSha256 = ComputeCombinedSha256(inputFileInfos);
        report.VersionLabel = definition.VersionLabel;
        report.SourceUrl = definition.SourceUrl;
        report.DownloadUrl = definition.DownloadUrl;
        report.Citation = definition.Citation;
        report.LicenceName = definition.LicenceName;
        report.LicenceUrl = definition.LicenceUrl;
        report.LicenceStatus = definition.LicenceStatus;
        report.NonCommercialOnly = definition.NonCommercialOnly;
        report.Notes = definition.Notes;
    }

    private static async Task<RangeDatasetImportReport> CompleteDatasetSqlAsync(RangeDatasetDefinition definition,
        RangeDatasetImportReport report, RangeDatasetSqlWriter sqlWriter,
        IReadOnlyList<ImportRunner.AnimalSummary> animals, string sqlPath, DateTimeOffset importedAt,
        CancellationToken cancellationToken)
    {
        await sqlWriter.FlushRowsAsync(cancellationToken);
        report.RowsWritten = sqlWriter.RowsWritten;
        report.SpeciesWritten = sqlWriter.NameKeys.Count;
        report.MatchedNameKeys = sqlWriter.NameKeys.ToHashSet(StringComparer.Ordinal);
        report.AnimalsByClass = CalculateCoverage(animals, report.MatchedNameKeys);
        report.Status = "imported";
        await sqlWriter.CompleteAsync(definition, report, importedAt, sqlPath, cancellationToken);
        report.SqlFile = Path.GetFileName(sqlPath);
        report.SqlFileInfo = await GetSqlFileInfoAsync(sqlPath, cancellationToken);
        return report;
    }

    private static IReadOnlyList<ResolvedRangeInput> ResolveInputFiles(string datasetKey, string rangeInputDir,
        string traitInputDir)
    {
        var requiredFiles = datasetKey switch
        {
            "mdd" => new[] { ("data", MddFileName) },
            "fishbase_range" => new[]
            {
                ("species", "fishbase_species.parquet"), ("country", "fishbase_country.parquet"),
                ("countref", "fishbase_countref.parquet")
            },
            _ => new[]
            {
                ("species", "sealifebase_species.parquet"), ("country", "sealifebase_country.parquet"),
                ("countref", "sealifebase_countref.parquet")
            }
        };
        return requiredFiles.Select(item =>
        {
            var path = FindInputFile(rangeInputDir, datasetKey, item.Item2) ??
                       FindInputFile(traitInputDir, datasetKey, item.Item2);
            return new ResolvedRangeInput(item.Item1, item.Item2, path);
        }).ToArray();
    }

    private static string? FindInputFile(string directory, string datasetKey, string fileName)
    {
        if (!Directory.Exists(directory))
        {
            return null;
        }

        var sourceFolder = datasetKey.StartsWith("sealifebase", StringComparison.Ordinal)
            ? "sealifebase"
            : datasetKey.StartsWith("fishbase", StringComparison.Ordinal)
                ? "fishbase"
                : string.Empty;
        var fileNames = new[]
        {
            fileName,
            fileName.Replace("fishbase_", string.Empty, StringComparison.OrdinalIgnoreCase),
            fileName.Replace("sealifebase_", string.Empty, StringComparison.OrdinalIgnoreCase)
        }.Distinct(StringComparer.OrdinalIgnoreCase);
        var candidates = fileNames.SelectMany(name => new[]
        {
            Path.Combine(directory, name),
            sourceFolder.Length == 0 ? Path.Combine(directory, name) : Path.Combine(directory, sourceFolder, name)
        }).Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var names = fileNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var file = Directory.EnumerateFiles(directory, "*", System.IO.SearchOption.TopDirectoryOnly)
            .FirstOrDefault(candidate => names.Contains(Path.GetFileName(candidate)));
        if (file is not null)
        {
            return file;
        }

        return sourceFolder.Length > 0 && Directory.Exists(Path.Combine(directory, sourceFolder))
            ? Directory.EnumerateFiles(Path.Combine(directory, sourceFolder), "*", System.IO.SearchOption.TopDirectoryOnly)
                .FirstOrDefault(candidate => names.Contains(Path.GetFileName(candidate)))
            : null;
    }

    private static RangeDatasetImportReport CreateDatasetReport(RangeDatasetDefinition definition,
        IReadOnlyList<ResolvedRangeInput> inputs) => new()
    {
        DatasetKey = definition.Key,
        DisplayName = definition.DisplayName,
        Status = "processing",
        InputFiles = inputs.Select(input => input.Path is null ? input.FileName : Path.GetFileName(input.Path)).ToList()
    };

    private static async Task AddCountryAsync(RangeDatasetImportReport report, RangeDatasetSqlWriter sqlWriter,
        ISet<string> unresolvedNames, string? nameKey, string? rawCountryName, string? rawCountryCode,
        CancellationToken cancellationToken)
    {
        if (nameKey is null)
        {
            Increment(report.SkippedReasons, "invalid_species_name");
            return;
        }

        var countryName = rawCountryName?.Trim();
        if (string.IsNullOrWhiteSpace(countryName))
        {
            Increment(report.SkippedReasons, "missing_country_name");
            return;
        }

        string? countryCode = null;
        var unresolved = false;
        if (RangeCountryCatalog.TryResolve(rawCountryCode, countryName, out var catalogCountry))
        {
            countryName = catalogCountry.Name;
            countryCode = catalogCountry.Code;
        }
        else
        {
            countryName = NormalizeCountryName(countryName);
            unresolved = true;
        }

        if (countryName.Length > 100)
        {
            Increment(report.SkippedReasons, "country_name_too_long");
            return;
        }

        if (unresolved)
        {
            unresolvedNames.Add(countryName);
        }

        if (!await sqlWriter.AddRowAsync(nameKey, countryName, countryCode, cancellationToken))
        {
            Increment(report.SkippedReasons, "duplicate_country_for_species");
        }
    }

    private static List<string> SplitCountryNames(string? distribution) =>
        string.IsNullOrWhiteSpace(distribution)
            ? []
            : distribution.Split(['|', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

    private static bool IsTrue(string? value) => value?.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "y";

    private static bool IsNativeOrEndemic(string? value) =>
        string.Equals(value?.Trim(), "native", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value?.Trim(), "endemic", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeCountryName(string value)
    {
        return Regex.Replace(value, @"\s+", " ").Trim();
    }

    private static void AddUnresolvedWarning(RangeDatasetImportReport report, IEnumerable<string> unresolvedNames)
    {
        var unresolved = unresolvedNames.Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(name => name, StringComparer.Ordinal)
            .ToArray();
        var count = unresolved.Length;
        report.UnresolvedCountryNameCount = count;
        report.UnresolvedCountryNames = unresolved.Take(20).ToList();
        if (count > 0)
        {
            report.Warnings.Add($"{count} country names could not be resolved and were retained as plain text.");
        }
    }

    private static Dictionary<string, RangeAnimalCoverage> CalculateCoverage(
        IReadOnlyList<ImportRunner.AnimalSummary> animals, IReadOnlySet<string> matchedNameKeys)
    {
        var coverage = new Dictionary<string, RangeAnimalCoverage>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in animals.GroupBy(animal => animal.TaxonomicClass, StringComparer.OrdinalIgnoreCase))
        {
            coverage[group.Key] = new RangeAnimalCoverage
            {
                AnimalCount = group.Count(),
                WithRangeRows = group.Count(animal => animal.NameKey is not null &&
                                                       matchedNameKeys.Contains(animal.NameKey))
            };
        }

        return coverage;
    }


    private static async Task<RangeSqlFileInfo> GetSqlFileInfoAsync(string path,
        CancellationToken cancellationToken)
    {
        var fileInfo = new FileInfo(path);
        return new RangeSqlFileInfo
        {
            FileName = fileInfo.Name,
            SizeBytes = fileInfo.Length,
            Sha256 = await ComputeSha256Async(path, cancellationToken)
        };
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken)).ToLowerInvariant();
    }

    private static string ComputeCombinedSha256(IEnumerable<RangeInputFileInfo> inputFiles)
    {
        var contents = string.Join("\n", inputFiles.OrderBy(file => file.FileName, StringComparer.Ordinal)
            .Select(file => $"{file.FileName}:{file.Sha256}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(contents))).ToLowerInvariant();
    }

    private static DataField RequireField(IReadOnlyDictionary<string, DataField> fields, string displayName,
        params string[] aliases) => TryRequireField(fields, aliases) ??
        throw new InvalidDataException($"Required parquet column '{displayName}' is missing.");

    private static DataField? TryRequireField(IReadOnlyDictionary<string, DataField> fields, params string[] aliases)
    {
        foreach (var alias in aliases)
        {
            if (fields.TryGetValue(alias, out var field))
            {
                return field;
            }
        }

        return null;
    }

    private static async Task<Array> ReadParquetColumnAsync(ParquetRowGroupReader rowGroup, DataField field)
    {
        var rowCount = rowGroup.RowCount;
        if (field.ClrType == typeof(string) || field.ClrType == typeof(ReadOnlyMemory<char>))
        {
            var values = new string?[rowCount];
            await rowGroup.ReadAsync(field, values.AsMemory());
            return values;
        }

        if (field.ClrType == typeof(int))
        {
            var values = new int?[rowCount];
            await rowGroup.ReadAsync<int>(field, values.AsMemory());
            return values;
        }

        if (field.ClrType == typeof(long))
        {
            var values = new long?[rowCount];
            await rowGroup.ReadAsync<long>(field, values.AsMemory());
            return values;
        }

        if (field.ClrType == typeof(short))
        {
            var values = new short?[rowCount];
            await rowGroup.ReadAsync<short>(field, values.AsMemory());
            return values;
        }

        if (field.ClrType == typeof(double))
        {
            var values = new double?[rowCount];
            await rowGroup.ReadAsync<double>(field, values.AsMemory());
            return values;
        }

        if (field.ClrType == typeof(float))
        {
            var values = new float?[rowCount];
            await rowGroup.ReadAsync<float>(field, values.AsMemory());
            return values;
        }

        if (field.ClrType == typeof(decimal))
        {
            var values = new decimal?[rowCount];
            await rowGroup.ReadAsync<decimal>(field, values.AsMemory());
            return values;
        }

        throw new InvalidDataException(
            $"Parquet column '{field.Name}' has unsupported value type '{field.ClrType.Name}'.");
    }

    private static string? ValueAt(Array values, int index)
    {
        var value = values.GetValue(index);
        if (value is null)
        {
            return null;
        }

        return value is ReadOnlyMemory<char> characters
            ? characters.ToString().Trim()
            : Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim();
    }

    private static string? Cell(IReadOnlyList<string> fields, int index) =>
        index >= 0 && index < fields.Count ? fields[index]?.Trim() : null;

    private static void Increment(IDictionary<string, int> counts, string key)
    {
        counts.TryGetValue(key, out var count);
        counts[key] = count + 1;
    }

    private sealed record RangeDatasetDefinition(string Key, string DisplayName, string VersionLabel,
        string SourceUrl, string DownloadUrl, string Citation, string LicenceName, string LicenceUrl,
        string LicenceStatus, bool NonCommercialOnly, string Notes);

    private sealed record ResolvedRangeInput(string Role, string FileName, string? Path);

    private sealed record FishSpecies(string NameKey);

    private sealed class RangeDatasetSqlWriter : IAsyncDisposable
    {
        private readonly string _partialPath;
        private readonly string _datasetKey;
        private readonly StreamWriter _writer;
        private readonly List<RangeDatasetRow> _batch = new(InsertBatchSize);
        private readonly HashSet<string> _rowKeys = new(StringComparer.OrdinalIgnoreCase);
        private bool _disposed;
        private bool _completed;

        private RangeDatasetSqlWriter(string partialPath, string datasetKey, StreamWriter writer)
        {
            _partialPath = partialPath;
            _datasetKey = datasetKey;
            _writer = writer;
        }

        public int RowsWritten { get; private set; }
        public HashSet<string> NameKeys { get; } = new(StringComparer.Ordinal);

        public static async Task<RangeDatasetSqlWriter> CreateAsync(string partialPath, string datasetKey,
            CancellationToken cancellationToken)
        {
            var stream = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None);
            var writer = new StreamWriter(stream, new UTF8Encoding(false));
            try
            {
                await writer.WriteLineAsync("SET NAMES utf8mb4;");
                await writer.WriteLineAsync("START TRANSACTION;");
                await writer.WriteLineAsync(
                    $"DELETE FROM `range_dataset_countries` WHERE `dataset_key` = {ImportRunner.SqlString(datasetKey)};");
                await writer.FlushAsync(cancellationToken);
                return new RangeDatasetSqlWriter(partialPath, datasetKey, writer);
            }
            catch
            {
                await writer.DisposeAsync();
                File.Delete(partialPath);
                throw;
            }
        }

        public async Task<bool> AddRowAsync(string nameKey, string countryName, string? countryCode,
            CancellationToken cancellationToken)
        {
            var countryIdentity = countryCode is null ? $"name:{countryName}" : $"code:{countryCode}";
            var rowKey = $"{nameKey}\u001f{countryIdentity}";
            if (!_rowKeys.Add(rowKey))
            {
                return false;
            }

            NameKeys.Add(nameKey);
            _batch.Add(new RangeDatasetRow(nameKey, countryName, countryCode));
            if (_batch.Count >= InsertBatchSize)
            {
                await FlushRowsAsync(cancellationToken);
            }

            return true;
        }

        public async Task CompleteAsync(RangeDatasetDefinition definition, RangeDatasetImportReport report,
            DateTimeOffset importedAt, string finalPath, CancellationToken cancellationToken)
        {
            await FlushRowsAsync(cancellationToken);
            var metadataColumns = new[]
            {
                "dataset_key", "display_name", "version_label", "source_url", "download_url", "citation",
                "licence_name", "licence_url", "licence_status", "non_commercial_only", "file_sha256",
                "row_count", "imported_at", "notes"
            };
            var importedAtText = importedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            var metadataValues = new[]
            {
                ImportRunner.SqlString(definition.Key), ImportRunner.SqlString(definition.DisplayName),
                ImportRunner.SqlString(definition.VersionLabel), ImportRunner.SqlString(definition.SourceUrl),
                ImportRunner.SqlString(definition.DownloadUrl), ImportRunner.SqlString(definition.Citation),
                ImportRunner.SqlString(definition.LicenceName), ImportRunner.SqlString(definition.LicenceUrl),
                ImportRunner.SqlString(definition.LicenceStatus), definition.NonCommercialOnly ? "1" : "0",
                ImportRunner.SqlString(report.InputSha256!), RowsWritten.ToString(CultureInfo.InvariantCulture),
                ImportRunner.SqlString(importedAtText), ImportRunner.SqlString(definition.Notes)
            };
            await _writer.WriteLineAsync("INSERT INTO `trait_dataset` (" +
                                         string.Join(", ", metadataColumns.Select(column => $"`{column}`")) +
                                         ") VALUES");
            await _writer.WriteLineAsync($"({string.Join(", ", metadataValues)})");
            await _writer.WriteLineAsync("ON DUPLICATE KEY UPDATE");
            for (var index = 1; index < metadataColumns.Length; index++)
            {
                var suffix = index == metadataColumns.Length - 1 ? ";" : ",";
                await _writer.WriteLineAsync(
                    $"    `{metadataColumns[index]}` = VALUES(`{metadataColumns[index]}`){suffix}");
            }

            await _writer.WriteLineAsync("COMMIT;");
            await _writer.FlushAsync(cancellationToken);
            await _writer.DisposeAsync();
            _disposed = true;
            try
            {
                File.Move(_partialPath, finalPath, true);
                _completed = true;
            }
            catch
            {
                if (File.Exists(_partialPath))
                {
                    File.Delete(_partialPath);
                }

                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                await _writer.DisposeAsync();
                _disposed = true;
            }

            if (!_completed && File.Exists(_partialPath))
            {
                File.Delete(_partialPath);
            }
        }

        public async Task FlushRowsAsync(CancellationToken cancellationToken)
        {
            if (_batch.Count == 0)
            {
                return;
            }

            await _writer.WriteLineAsync(
                "INSERT INTO `range_dataset_countries` (`dataset_key`, `name_key`, `country_name`, `country_code`) VALUES");
            for (var index = 0; index < _batch.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = _batch[index];
                var countryCode = row.CountryCode is null ? "NULL" : ImportRunner.SqlString(row.CountryCode);
                var suffix = index == _batch.Count - 1 ? ";" : ",";
                await _writer.WriteLineAsync(
                    $"({ImportRunner.SqlString(_datasetKey)}, {ImportRunner.SqlString(row.NameKey)}, {ImportRunner.SqlString(row.CountryName)}, {countryCode}){suffix}");
            }

            RowsWritten += _batch.Count;
            _batch.Clear();
            await _writer.FlushAsync(cancellationToken);
        }
    }

    private sealed record RangeDatasetRow(string NameKey, string CountryName, string? CountryCode);

    private sealed class CsvColumnMap(IReadOnlyList<string> headers)
    {
        private readonly Dictionary<string, int> _columns = headers.Select((header, index) => (header, index))
            .Where(item => !string.IsNullOrWhiteSpace(item.header))
            .GroupBy(item => item.header.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().index, StringComparer.OrdinalIgnoreCase);

        public int RequireAny(params string[] names)
        {
            foreach (var name in names)
            {
                if (_columns.TryGetValue(name, out var index))
                {
                    return index;
                }
            }

            throw new InvalidDataException($"Required MDD column '{string.Join("' or '", names)}' is missing.");
        }
    }
}

internal sealed record RangeImportRunResult(bool Failed);

internal sealed class RangeImportReport
{
    public DateTimeOffset ImportedAt { get; set; }
    public Dictionary<string, RangeSqlFileInfo> SqlFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<RangeDatasetImportReport> Datasets { get; set; } = [];
    public Dictionary<string, RangeAnimalCoverage> AnimalsByClass { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

internal sealed class RangeDatasetImportReport
{
    public string DatasetKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? VersionLabel { get; set; }
    public string? SourceUrl { get; set; }
    public string? DownloadUrl { get; set; }
    public string? Citation { get; set; }
    public string? LicenceName { get; set; }
    public string? LicenceUrl { get; set; }
    public string? LicenceStatus { get; set; }
    public bool NonCommercialOnly { get; set; }
    public string? Notes { get; set; }
    public List<string> InputFiles { get; set; } = [];
    public List<RangeInputFileInfo> InputFileDetails { get; set; } = [];
    public string? InputSha256 { get; set; }
    public int RowsRead { get; set; }
    public int SpeciesRowsRead { get; set; }
    public int CountryReferenceRowsRead { get; set; }
    public int RowsWritten { get; set; }
    public int SpeciesWritten { get; set; }
    public int RowsSkipped { get; set; }
    public Dictionary<string, int> SkippedReasons { get; set; } = new(StringComparer.Ordinal);
    public List<string> Warnings { get; set; } = [];
    public int UnresolvedCountryNameCount { get; set; }
    public List<string> UnresolvedCountryNames { get; set; } = [];
    public Dictionary<string, RangeAnimalCoverage> AnimalsByClass { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    [JsonIgnore]
    public HashSet<string> MatchedNameKeys { get; set; } = new(StringComparer.Ordinal);
    public string? SqlFile { get; set; }
    public RangeSqlFileInfo? SqlFileInfo { get; set; }
    public string? Message { get; set; }
}

internal sealed class RangeInputFileInfo
{
    public string FileName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

internal sealed class RangeSqlFileInfo
{
    public string FileName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

internal sealed class RangeAnimalCoverage
{
    public int AnimalCount { get; set; }
    public int WithRangeRows { get; set; }
}