using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AnimalDatabase.Api.Services;
using TraitDatasetImporter.Parsing;

namespace TraitDatasetImporter;

internal static class ImportRunner
{
    private const int InsertBatchSize = 500;
    private static readonly string[] SpeciesColumns =
    [
        "dataset_key", "name_key", "source_name", "source_taxon_id", "length_mm", "length_kind", "mass_g",
        "mass_kind", "lifespan_months", "lifespan_origin", "activity_pattern", "data_quality", "sample_size"
    ];

    public static async Task<int> RunAsync(
        string inputDir,
        string outputDir,
        string? animalsJsonPath = null,
        string? onlyDatasetKey = null,
        DateTimeOffset? importedAt = null,
        Action<string>? writeLine = null,
        Action<string>? writeError = null,
        CancellationToken cancellationToken = default,
        string? rangeInputDir = null)
    {
        if (!Directory.Exists(inputDir))
        {
            throw new DirectoryNotFoundException($"Input directory was not found: {inputDir}");
        }

        if (onlyDatasetKey is not null &&
            !DatasetDefinitions.All.Any(dataset => dataset.Key.Equals(onlyDatasetKey, StringComparison.OrdinalIgnoreCase)) &&
            !RangeImportRunner.IsRangeDatasetKey(onlyDatasetKey))
        {
            throw new ArgumentException($"Unknown dataset key '{onlyDatasetKey}'.");
        }

        List<AnimalSummary> animals = animalsJsonPath is null ? [] : ReadAnimals(animalsJsonPath);
        var animalKeys = animals.Select(animal => animal.NameKey).Where(key => key is not null)
            .ToHashSet(StringComparer.Ordinal);
        var effectiveImportedAt = (importedAt ?? DateTimeOffset.UtcNow).ToUniversalTime();
        Directory.CreateDirectory(outputDir);
        var fullOutputDir = Path.GetFullPath(outputDir);
        var sqlPath = Path.Combine(fullOutputDir, "trusted_datasets_import.sql");
        var reportPath = Path.Combine(fullOutputDir, "trusted_datasets_report.json");
        var report = new ImportReport
        {
            ImportedAt = effectiveImportedAt,
            SqlFile = Path.GetFileName(sqlPath),
            Datasets = []
        };
        var failed = false;

        await using (var sqlStream = new FileStream(sqlPath, FileMode.Create, FileAccess.Write, FileShare.None))
        await using (var sqlWriter = new StreamWriter(sqlStream, new UTF8Encoding(false)))
        {
            await sqlWriter.WriteLineAsync("SET NAMES utf8mb4;");
            foreach (var dataset in DatasetDefinitions.All)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (onlyDatasetKey is not null &&
                    !dataset.Key.Equals(onlyDatasetKey, StringComparison.OrdinalIgnoreCase))
                {
                    report.Datasets.Add(new DatasetReport
                    {
                        DatasetKey = dataset.Key,
                        DisplayName = dataset.DisplayName,
                        FileName = dataset.FileName,
                        Status = "not_selected"
                    });
                    continue;
                }

                var inputPath = Path.Combine(inputDir, dataset.FileName);
                if (!File.Exists(inputPath))
                {
                    var message = $"Missing file for dataset '{dataset.Key}': {inputPath}; skipping.";
                    writeLine?.Invoke(message);
                    report.Datasets.Add(new DatasetReport
                    {
                        DatasetKey = dataset.Key,
                        DisplayName = dataset.DisplayName,
                        FileName = dataset.FileName,
                        Status = "missing",
                        Message = message
                    });
                    continue;
                }

                try
                {
                    var datasetReport = await ImportDatasetAsync(
                        dataset, inputPath, fullOutputDir, sqlWriter, animals, animalKeys, effectiveImportedAt,
                        cancellationToken);
                    report.Datasets.Add(datasetReport);
                    writeLine?.Invoke(
                        $"Imported {datasetReport.RowsWritten} rows for '{dataset.Key}' from {dataset.FileName}.");
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    failed = true;
                    writeError?.Invoke($"Dataset '{dataset.Key}' failed: {exception.Message}");
                    report.Datasets.Add(new DatasetReport
                    {
                        DatasetKey = dataset.Key,
                        DisplayName = dataset.DisplayName,
                        FileName = dataset.FileName,
                        Status = "failed",
                        Message = exception.Message
                    });
                }
            }
        }

        await File.WriteAllTextAsync(reportPath,
            JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = true
            }), new UTF8Encoding(false), cancellationToken);
        writeLine?.Invoke($"Wrote SQL to {sqlPath}.");
        writeLine?.Invoke($"Wrote report to {reportPath}.");
        if (RangeImportRunner.IsRangeDatasetKey(onlyDatasetKey) ||
            rangeInputDir is not null && onlyDatasetKey is null)
        {
            var rangeResult = await RangeImportRunner.RunAsync(rangeInputDir ?? inputDir, inputDir, fullOutputDir,
                animalsJsonPath is null ? [] : animals, effectiveImportedAt, onlyDatasetKey, writeLine, writeError,
                cancellationToken);
            failed |= rangeResult.Failed;
        }

        return failed ? 1 : 0;
    }

    private static async Task<DatasetReport> ImportDatasetAsync(
        DatasetDefinition dataset,
        string inputPath,
        string outputDir,
        StreamWriter sqlWriter,
        IReadOnlyList<AnimalSummary> animals,
        IReadOnlySet<string?> animalKeys,
        DateTimeOffset importedAt,
        CancellationToken cancellationToken)
    {
        var fileInfo = new FileInfo(inputPath);
        var sha256 = await ComputeSha256Async(inputPath, cancellationToken);
        var spoolPath = Path.Combine(outputDir, $".{dataset.Key}-{Guid.NewGuid():N}.sql.tmp");
        var report = new DatasetReport
        {
            DatasetKey = dataset.Key,
            DisplayName = dataset.DisplayName,
            FileName = dataset.FileName,
            FileSizeBytes = fileInfo.Length,
            Sha256 = sha256,
            Status = "imported"
        };
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var matchedAnimalRows = new Dictionary<string, TraitPresence>(StringComparer.Ordinal);
        var batch = new List<string>(InsertBatchSize);

        try
        {
            await using (var spoolStream = new FileStream(spoolPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await using (var spoolWriter = new StreamWriter(spoolStream, new UTF8Encoding(false)))
            {
                await foreach (var parsedRow in dataset.ReadRows(inputPath).WithCancellation(cancellationToken))
                {
                    report.RowsRead++;
                    var nameKey = ScientificNameKey.Create(parsedRow.SourceName);
                    if (nameKey is null)
                    {
                        Increment(report.SkippedReasons, "no_key");
                        continue;
                    }

                    if (!seenKeys.Add(nameKey))
                    {
                        Increment(report.SkippedReasons, "duplicate_name_key");
                        continue;
                    }

                    if (!HasValues(parsedRow))
                    {
                        Increment(report.SkippedReasons, "no_values");
                        continue;
                    }

                    var presence = new TraitPresence(
                        parsedRow.LengthMm is not null,
                        parsedRow.MassGrams is not null,
                        parsedRow.LifespanMonths is not null,
                        parsedRow.ActivityPattern is not null);
                    report.RowsWritten++;
                    report.RowsWithLength += presence.Length ? 1 : 0;
                    report.RowsWithMass += presence.Mass ? 1 : 0;
                    report.RowsWithLifespan += presence.Lifespan ? 1 : 0;
                    report.RowsWithActivityPattern += presence.ActivityPattern ? 1 : 0;
                    if (animalKeys.Contains(nameKey))
                    {
                        matchedAnimalRows[nameKey] = presence;
                    }

                    if (report.SampleRows.Count < 10)
                    {
                        report.SampleRows.Add(new SampleTraitRow
                        {
                            SourceName = parsedRow.SourceName,
                            SourceTaxonId = parsedRow.SourceTaxonId,
                            NameKey = nameKey,
                            LengthMm = parsedRow.LengthMm,
                            LengthKind = parsedRow.LengthKind,
                            MassGrams = parsedRow.MassGrams,
                            MassKind = parsedRow.MassKind,
                            LifespanMonths = parsedRow.LifespanMonths,
                            LifespanOrigin = parsedRow.LifespanOrigin,
                            ActivityPattern = parsedRow.ActivityPattern,
                            DataQuality = parsedRow.DataQuality,
                            SampleSize = parsedRow.SampleSize
                        });
                    }

                    batch.Add(FormatSpeciesRow(dataset.Key, nameKey, parsedRow));
                    if (batch.Count == InsertBatchSize)
                    {
                        await WriteInsertBatchAsync(spoolWriter, batch, cancellationToken);
                        batch.Clear();
                    }
                }

                if (batch.Count > 0)
                {
                    await WriteInsertBatchAsync(spoolWriter, batch, cancellationToken);
                }
            }

            report.RowsSkipped = report.SkippedReasons.Values.Sum();
            if (animals.Count > 0)
            {
                report.AnimalsByClass = CalculateCoverage(animals, matchedAnimalRows);
            }

            await WriteDatasetSqlAsync(sqlWriter, spoolPath, dataset, report.RowsWritten, sha256,
                importedAt, cancellationToken);
            return report;
        }
        finally
        {
            if (File.Exists(spoolPath))
            {
                File.Delete(spoolPath);
            }
        }
    }

    private static bool HasValues(ParsedTraitRow row)
    {
        return row.LengthMm is not null || row.MassGrams is not null || row.LifespanMonths is not null ||
               row.ActivityPattern is not null;
    }

    private static void Increment(IDictionary<string, int> counts, string key)
    {
        counts.TryGetValue(key, out var count);
        counts[key] = count + 1;
    }

    private static string FormatSpeciesRow(string datasetKey, string nameKey, ParsedTraitRow row)
    {
        var values = new[]
        {
            SqlString(datasetKey), SqlString(nameKey), SqlNullableString(row.SourceName),
            SqlNullableString(row.SourceTaxonId), SqlDecimal(row.LengthMm), SqlNullableString(row.LengthKind),
            SqlDecimal(row.MassGrams), SqlNullableString(row.MassKind), SqlDecimal(row.LifespanMonths, "0.#"),
            SqlNullableString(row.LifespanOrigin), SqlNullableString(row.ActivityPattern),
            SqlNullableString(row.DataQuality), SqlNullableString(row.SampleSize)
        };
        return $"({string.Join(", ", values)})";
    }

    private static async Task WriteInsertBatchAsync(
        StreamWriter writer,
        IReadOnlyList<string> values,
        CancellationToken cancellationToken)
    {
        await writer.WriteAsync("INSERT INTO `trait_dataset_species` (");
        await writer.WriteAsync(string.Join(", ", SpeciesColumns.Select(SqlIdentifier)));
        await writer.WriteLineAsync(") VALUES");
        for (var index = 0; index < values.Count; index++)
        {
            await writer.WriteAsync(values[index]);
            await writer.WriteLineAsync(index == values.Count - 1 ? ";" : ",");
        }

        await writer.FlushAsync(cancellationToken);
    }

    private static async Task WriteDatasetSqlAsync(
        StreamWriter sqlWriter,
        string spoolPath,
        DatasetDefinition dataset,
        int rowCount,
        string sha256,
        DateTimeOffset importedAt,
        CancellationToken cancellationToken)
    {
        await sqlWriter.WriteLineAsync("START TRANSACTION;");
        await sqlWriter.WriteLineAsync(
            $"DELETE FROM `trait_dataset_species` WHERE `dataset_key` = {SqlString(dataset.Key)};");
        await using (var spoolStream = new FileStream(spoolPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var spoolReader = new StreamReader(spoolStream, Encoding.UTF8))
        {
            var buffer = new char[8192];
            int charactersRead;
            while ((charactersRead = await spoolReader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
            {
                await sqlWriter.WriteAsync(buffer.AsMemory(0, charactersRead), cancellationToken);
            }
        }

        var importedAtText = importedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var metadataValues = new[]
        {
            SqlString(dataset.Key), SqlString(dataset.DisplayName), SqlString(dataset.VersionLabel),
            SqlString(dataset.SourceUrl), SqlString(dataset.DownloadUrl), SqlString(dataset.Citation),
            SqlString(dataset.LicenceName), SqlNullableString(dataset.LicenceUrl), SqlString(dataset.LicenceStatus),
            dataset.NonCommercialOnly ? "1" : "0", SqlString(sha256), rowCount.ToString(CultureInfo.InvariantCulture),
            SqlString(importedAtText), SqlNullableString(dataset.Notes)
        };
        var metadataColumns = new[]
        {
            "dataset_key", "display_name", "version_label", "source_url", "download_url", "citation",
            "licence_name", "licence_url", "licence_status", "non_commercial_only", "file_sha256", "row_count",
            "imported_at", "notes"
        };
        await sqlWriter.WriteAsync("INSERT INTO `trait_dataset` (");
        await sqlWriter.WriteAsync(string.Join(", ", metadataColumns.Select(SqlIdentifier)));
        await sqlWriter.WriteLineAsync(") VALUES");
        await sqlWriter.WriteLineAsync($"({string.Join(", ", metadataValues)})");
        await sqlWriter.WriteLineAsync("ON DUPLICATE KEY UPDATE");
        for (var index = 1; index < metadataColumns.Length; index++)
        {
            var suffix = index == metadataColumns.Length - 1 ? ";" : ",";
            await sqlWriter.WriteLineAsync(
                $"    {SqlIdentifier(metadataColumns[index])} = VALUES({SqlIdentifier(metadataColumns[index])}){suffix}");
        }

        await sqlWriter.WriteLineAsync("COMMIT;");
        await sqlWriter.FlushAsync(cancellationToken);
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    internal static List<AnimalSummary> ReadAnimals(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Animals JSON file was not found.", path);
        }

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var array = document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement
            : TryGetProperty(document.RootElement, "animals", out var animalsElement) &&
              animalsElement.ValueKind == JsonValueKind.Array
                ? animalsElement
                : throw new InvalidDataException("Animals JSON must contain an array of animal rows.");
        var result = new List<AnimalSummary>();
        foreach (var animal in array.EnumerateArray())
        {
            var scientificName = StringProperty(animal, "scientificName");
            var taxonomicClass = StringProperty(animal, "taxonomicClass");
            result.Add(new AnimalSummary(
                string.IsNullOrWhiteSpace(taxonomicClass) ? "Unknown" : taxonomicClass,
                ScientificNameKey.Create(scientificName)));
        }

        return result;
    }

    private static Dictionary<string, ClassCoverageReport> CalculateCoverage(
        IReadOnlyList<AnimalSummary> animals,
        IReadOnlyDictionary<string, TraitPresence> matchedRows)
    {
        var coverage = new Dictionary<string, ClassCoverageReport>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in animals.GroupBy(animal => animal.TaxonomicClass, StringComparer.OrdinalIgnoreCase))
        {
            var classCoverage = new ClassCoverageReport { AnimalCount = group.Count() };
            foreach (var animal in group)
            {
                if (animal.NameKey is null || !matchedRows.TryGetValue(animal.NameKey, out var presence))
                {
                    continue;
                }

                classCoverage.RowsMatched++;
                classCoverage.WithLength += presence.Length ? 1 : 0;
                classCoverage.WithMass += presence.Mass ? 1 : 0;
                classCoverage.WithLifespan += presence.Lifespan ? 1 : 0;
            }

            coverage[group.Key] = classCoverage;
        }

        return coverage;
    }

    private static string? StringProperty(JsonElement element, string propertyName)
    {
        return TryGetProperty(element, propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
    }

    private static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string SqlIdentifier(string identifier) => $"`{identifier.Replace("`", "``")}`";

    private static string SqlNullableString(string? value) => value is null ? "NULL" : SqlString(value);

    internal static string SqlString(string value)
    {
        var escaped = new StringBuilder(value.Length + 8);
        foreach (var character in value)
        {
            switch (character)
            {
                case '\0':
                    escaped.Append("\\0");
                    break;
                case '\b':
                    escaped.Append("\\b");
                    break;
                case '\n':
                    escaped.Append("\\n");
                    break;
                case '\r':
                    escaped.Append("\\r");
                    break;
                case '\t':
                    escaped.Append("\\t");
                    break;
                case '\u001a':
                    escaped.Append("\\Z");
                    break;
                case '\\':
                    escaped.Append("\\\\");
                    break;
                case '\'':
                    escaped.Append("''");
                    break;
                default:
                    escaped.Append(character);
                    break;
            }
        }

        return $"'{escaped}'";
    }

    private static string SqlDecimal(decimal? value, string format = "0.###") =>
        value?.ToString(format, CultureInfo.InvariantCulture) ?? "NULL";

    internal sealed record AnimalSummary(string TaxonomicClass, string? NameKey);

    private readonly record struct TraitPresence(bool Length, bool Mass, bool Lifespan, bool ActivityPattern);
}

internal sealed class ImportReport
{
    public DateTimeOffset ImportedAt { get; set; }
    public string SqlFile { get; set; } = string.Empty;
    public List<DatasetReport> Datasets { get; set; } = [];
}

internal sealed class DatasetReport
{
    public string DatasetKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public long? FileSizeBytes { get; set; }
    public string? Sha256 { get; set; }
    public int RowsRead { get; set; }
    public int RowsWritten { get; set; }
    public int RowsSkipped { get; set; }
    public Dictionary<string, int> SkippedReasons { get; set; } = new(StringComparer.Ordinal);
    public int RowsWithLength { get; set; }
    public int RowsWithMass { get; set; }
    public int RowsWithLifespan { get; set; }
    public int RowsWithActivityPattern { get; set; }
    public List<SampleTraitRow> SampleRows { get; set; } = [];
    public Dictionary<string, ClassCoverageReport> AnimalsByClass { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? Message { get; set; }
}

internal sealed class SampleTraitRow
{
    public string? SourceName { get; set; }
    public string? SourceTaxonId { get; set; }
    public string NameKey { get; set; } = string.Empty;
    public decimal? LengthMm { get; set; }
    public string? LengthKind { get; set; }
    public decimal? MassGrams { get; set; }
    public string? MassKind { get; set; }
    public decimal? LifespanMonths { get; set; }
    public string? LifespanOrigin { get; set; }
    public string? ActivityPattern { get; set; }
    public string? DataQuality { get; set; }
    public string? SampleSize { get; set; }
}

internal sealed class ClassCoverageReport
{
    public int AnimalCount { get; set; }
    public int RowsMatched { get; set; }
    public int WithLength { get; set; }
    public int WithMass { get; set; }
    public int WithLifespan { get; set; }
}