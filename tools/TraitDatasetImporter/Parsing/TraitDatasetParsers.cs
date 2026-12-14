using System.Globalization;
using System.Text;
using AnimalDatabase.Api.Services;
using ExcelDataReader;
using Microsoft.VisualBasic.FileIO;
using Parquet;
using Parquet.Data;
using Parquet.Schema;

namespace TraitDatasetImporter.Parsing;

internal static class TraitDatasetParsers
{
    private const string ReptTraitsTotalLength = "Maximum total length (\"TL\", mm)";
    private const string ReptTraitsSnoutVentLength =
        "Maximum length (\"SVL\", mm)/straight carapace length for turtles (\"SCL\", mm)";

    static TraitDatasetParsers()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static IAsyncEnumerable<ParsedTraitRow> ReadAnAge(string path) => AsAsync(ReadAnAgeRows(path));

    public static IAsyncEnumerable<ParsedTraitRow> ReadCombine(string path) => AsAsync(ReadCombineRows(path));

    public static IAsyncEnumerable<ParsedTraitRow> ReadAvonet(string path) => AsAsync(ReadAvonetRows(path));

    public static IAsyncEnumerable<ParsedTraitRow> ReadAmphiBio(string path) => AsAsync(ReadAmphiBioRows(path));

    public static IAsyncEnumerable<ParsedTraitRow> ReadReptTraits(string path) => AsAsync(ReadReptTraitsRows(path));

    public static IAsyncEnumerable<ParsedTraitRow> ReadFishParquet(string path, string datasetKey) =>
        ReadFishParquetRows(path, datasetKey);

    private static IEnumerable<ParsedTraitRow> ReadAnAgeRows(string path)
    {
        using var rows = ReadDelimitedRows(path, '\t', Encoding.UTF8).GetEnumerator();
        if (!rows.MoveNext())
        {
            yield break;
        }

        var columns = new ColumnMap(rows.Current);
        var genusColumn = columns.Require("Genus");
        var speciesColumn = columns.Require("Species");
        var weightColumn = columns.Require("Adult weight (g)");
        var longevityColumn = columns.Require("Maximum longevity (yrs)");
        var originColumn = columns.Require("Specimen origin");
        var qualityColumn = columns.Require("Data quality");
        var sampleSizeColumn = columns.Require("Sample size");

        while (rows.MoveNext())
        {
            var row = rows.Current;
            var mass = ParsePositive(Cell(row, weightColumn));
            var lifespan = ParsePositive(Cell(row, longevityColumn));
            var massGrams = RoundPositive(mass, UnitConversion.GramsToGrams);
            var lifespanMonths = RoundPositive(lifespan, UnitConversion.YearsToMonths);
            yield return new ParsedTraitRow(
                ScientificName(Cell(row, genusColumn), Cell(row, speciesColumn)),
                MassGrams: massGrams,
                MassKind: massGrams is null ? null : "adult",
                LifespanMonths: lifespanMonths,
                LifespanOrigin: lifespanMonths is null ? null : MapAnAgeOrigin(Cell(row, originColumn)),
                DataQuality: Cell(row, qualityColumn),
                SampleSize: Cell(row, sampleSizeColumn));
        }
    }

    private static IEnumerable<ParsedTraitRow> ReadCombineRows(string path)
    {
        using var rows = ReadDelimitedRows(path, ',', Encoding.UTF8).GetEnumerator();
        if (!rows.MoveNext())
        {
            yield break;
        }

        var columns = new ColumnMap(rows.Current);
        var nameColumn = columns.Require("iucn2020_binomial");
        var lengthColumn = columns.Require("adult_body_length_mm");
        var massColumn = columns.Require("adult_mass_g");
        var lifespanColumn = columns.Require("max_longevity_d");

        while (rows.MoveNext())
        {
            var row = rows.Current;
            var length = ParsePositive(Cell(row, lengthColumn));
            var mass = ParsePositive(Cell(row, massColumn));
            var days = ParsePositive(Cell(row, lifespanColumn));
            var lengthMm = RoundPositive(length, UnitConversion.MillimetresToMillimetres);
            var massGrams = RoundPositive(mass, UnitConversion.GramsToGrams);
            var lifespanMonths = RoundPositive(days, value => UnitConversion.RoundMonths(value / 30.4375m));
            yield return new ParsedTraitRow(
                Cell(row, nameColumn),
                LengthMm: lengthMm,
                LengthKind: lengthMm is null ? null : "head_body",
                MassGrams: massGrams,
                MassKind: massGrams is null ? null : "mean",
                LifespanMonths: lifespanMonths,
                LifespanOrigin: lifespanMonths is null ? null : "unknown");
        }
    }

    private static IEnumerable<ParsedTraitRow> ReadAvonetRows(string path)
    {
        foreach (var row in ReadAvonetSheet(path, "AVONET1_BirdLife", "Species1"))
        {
            yield return row;
        }

        foreach (var row in ReadAvonetSheet(path, "AVONET2_eBird", "Species2"))
        {
            yield return row;
        }
    }

    private static IEnumerable<ParsedTraitRow> ReadAvonetSheet(string path, string sheetName, string speciesColumn)
    {
        using var stream = File.OpenRead(path);
        using var reader = ExcelReaderFactory.CreateReader(stream);
        do
        {
            if (!reader.Name.Equals(sheetName, StringComparison.Ordinal))
            {
                continue;
            }

            if (!reader.Read())
            {
                yield break;
            }

            var headers = ReadHeaders(reader);
            var nameIndex = headers.Require(speciesColumn);
            var massIndex = headers.Require("Mass");
            while (reader.Read())
            {
                var name = ExcelCell(reader, nameIndex);
                var mass = ParsePositive(ExcelCell(reader, massIndex));
                var massGrams = RoundPositive(mass, UnitConversion.GramsToGrams);
                yield return new ParsedTraitRow(
                    name,
                    MassGrams: massGrams,
                    MassKind: massGrams is null ? null : "mean");
            }

            yield break;
        } while (reader.NextResult());

        throw new InvalidDataException($"The workbook sheet '{sheetName}' was not found.");
    }

    private static IEnumerable<ParsedTraitRow> ReadAmphiBioRows(string path)
    {
        using var rows = ReadDelimitedRows(path, ',', Encoding.Latin1).GetEnumerator();
        if (!rows.MoveNext())
        {
            yield break;
        }

        var columns = new ColumnMap(rows.Current);
        var nameColumn = columns.Require("Species");
        var orderColumn = columns.Require("Order");
        var lengthColumn = columns.Require("Body_size_mm");
        var massColumn = columns.Require("Body_mass_g");
        var lifespanColumn = columns.Require("Longevity_max_y");
        var diurnalColumn = columns.Require("Diu");
        var nocturnalColumn = columns.Require("Noc");
        var crepuscularColumn = columns.Require("Crepu");

        while (rows.MoveNext())
        {
            var row = rows.Current;
            var length = ParsePositive(Cell(row, lengthColumn));
            var mass = ParsePositive(Cell(row, massColumn));
            var lifespan = ParsePositive(Cell(row, lifespanColumn));
            var lengthMm = RoundPositive(length, UnitConversion.MillimetresToMillimetres);
            var massGrams = RoundPositive(mass, UnitConversion.GramsToGrams);
            var lifespanMonths = RoundPositive(lifespan, UnitConversion.YearsToMonths);
            yield return new ParsedTraitRow(
                Cell(row, nameColumn),
                LengthMm: lengthMm,
                LengthKind: lengthMm is null ? null : MapAmphiBioLengthKind(Cell(row, orderColumn)),
                MassGrams: massGrams,
                MassKind: massGrams is null ? null : "max",
                LifespanMonths: lifespanMonths,
                LifespanOrigin: lifespanMonths is null ? null : "unknown",
                ActivityPattern: MapAmphiBioActivity(
                    Cell(row, diurnalColumn), Cell(row, nocturnalColumn), Cell(row, crepuscularColumn)));
        }
    }

    private static IEnumerable<ParsedTraitRow> ReadReptTraitsRows(string path)
    {
        foreach (var row in ReadReptTraitsSheet(path))
        {
            yield return row;
        }
    }

    private static IEnumerable<ParsedTraitRow> ReadReptTraitsSheet(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = ExcelReaderFactory.CreateReader(stream);
        do
        {
            if (!reader.Name.Equals("Data", StringComparison.Ordinal))
            {
                continue;
            }

            if (!reader.Read())
            {
                yield break;
            }

            var headers = ReadHeaders(reader);
            var nameColumn = headers.Require("Species");
            var orderColumn = headers.Require("Order");
            var longevityColumn = headers.Require("Maximum Longevity (years)");
            var massColumn = headers.Require("Maximum body mass (g)");
            var totalLengthColumn = headers.RequireAny(
                ReptTraitsTotalLength,
                "Maximum total length (TL, mm)");
            var snoutVentLengthColumn = headers.RequireAny(
                ReptTraitsSnoutVentLength,
                "Maximum length (SVL, mm)/straight carapace length for turtles (SCL, mm)");
            var activityColumn = headers.Require("Active time");

            while (reader.Read())
            {
                var totalLength = ParsePositive(ExcelCell(reader, totalLengthColumn));
                var fallbackLength = ParsePositive(ExcelCell(reader, snoutVentLengthColumn));
                var order = ExcelCell(reader, orderColumn);
                var totalLengthMm = RoundPositive(totalLength, UnitConversion.MillimetresToMillimetres);
                var fallbackLengthMm = RoundPositive(fallbackLength, UnitConversion.MillimetresToMillimetres);
                var lengthMm = totalLengthMm ?? fallbackLengthMm;
                var lengthKind = totalLengthMm is not null
                    ? "total"
                    : IsOrder(order, "Testudines") ? "carapace" : "snout_vent";
                var mass = ParsePositive(ExcelCell(reader, massColumn));
                var longevity = ParsePositive(ExcelCell(reader, longevityColumn));
                var massGrams = RoundPositive(mass, UnitConversion.GramsToGrams);
                var lifespanMonths = RoundPositive(longevity, UnitConversion.YearsToMonths);
                yield return new ParsedTraitRow(
                    ExcelCell(reader, nameColumn),
                    LengthMm: lengthMm,
                    LengthKind: lengthMm is null ? null : lengthKind,
                    MassGrams: massGrams,
                    MassKind: massGrams is null ? null : "max",
                    LifespanMonths: lifespanMonths,
                    LifespanOrigin: lifespanMonths is null ? null : "unknown",
                    ActivityPattern: MapClearActivity(ExcelCell(reader, activityColumn)));
            }

            yield break;
        } while (reader.NextResult());

        throw new InvalidDataException("The workbook sheet 'Data' was not found.");
    }

    private static async IAsyncEnumerable<ParsedTraitRow> ReadFishParquetRows(string path, string datasetKey)
    {
        await using var stream = File.OpenRead(path);
        await using var reader = await ParquetReader.CreateAsync(stream);
        var fields = reader.Schema.GetDataFields();
        var fieldMap = fields.ToDictionary(field => field.Name, StringComparer.OrdinalIgnoreCase);
        var genusField = RequireField(fieldMap, "Genus");
        var speciesField = RequireField(fieldMap, "Species");
        var taxonIdField = RequireField(fieldMap, "SpecCode");
        var lengthField = RequireField(fieldMap, "Length");
        var lengthTypeField = RequireField(fieldMap, "LTypeMaxM");
        var massField = RequireField(fieldMap, "Weight");
        var lifespanField = RequireField(fieldMap, "LongevityWild");

        for (var groupIndex = 0; groupIndex < reader.RowGroupCount; groupIndex++)
        {
            using var rowGroup = reader.OpenRowGroupReader(groupIndex);
            var genus = await ReadParquetColumnAsync(rowGroup, genusField);
            var species = await ReadParquetColumnAsync(rowGroup, speciesField);
            var taxonIds = await ReadParquetColumnAsync(rowGroup, taxonIdField);
            var lengths = await ReadParquetColumnAsync(rowGroup, lengthField);
            var lengthTypes = await ReadParquetColumnAsync(rowGroup, lengthTypeField);
            var masses = await ReadParquetColumnAsync(rowGroup, massField);
            var lifespans = await ReadParquetColumnAsync(rowGroup, lifespanField);

            for (var rowIndex = 0; rowIndex < genus.Length; rowIndex++)
            {
                var length = ParsePositive(ArrayCell(lengths, rowIndex));
                var mass = ParsePositive(ArrayCell(masses, rowIndex));
                var lifespan = ParsePositive(ArrayCell(lifespans, rowIndex));
                var lengthCode = ArrayCell(lengthTypes, rowIndex);
                var lengthMm = RoundPositive(length, UnitConversion.CentimetresToMillimetres);
                var massGrams = RoundPositive(mass, UnitConversion.GramsToGrams);
                var lifespanMonths = RoundPositive(lifespan, UnitConversion.YearsToMonths);
                yield return new ParsedTraitRow(
                    ScientificName(ArrayCell(genus, rowIndex), ArrayCell(species, rowIndex)),
                    ArrayCell(taxonIds, rowIndex),
                    lengthMm,
                    lengthMm is null ? null : MapFishLengthKind(lengthCode),
                    massGrams,
                    massGrams is null ? null : "max",
                    lifespanMonths,
                    lifespanMonths is null ? null : "wild");
            }
        }
    }

    private static IEnumerable<string[]> ReadDelimitedRows(string path, char delimiter, Encoding encoding)
    {
        using var parser = new TextFieldParser(path, encoding, detectEncoding: true)
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(delimiter.ToString());
        while (!parser.EndOfData)
        {
            var fields = parser.ReadFields();
            if (fields is not null)
            {
                yield return fields;
            }
        }
    }

    private static ColumnMap ReadHeaders(IExcelDataReader reader)
    {
        var headers = new string[reader.FieldCount];
        for (var index = 0; index < headers.Length; index++)
        {
            headers[index] = ExcelCell(reader, index);
        }

        return new ColumnMap(headers);
    }

    private static async IAsyncEnumerable<ParsedTraitRow> AsAsync(IEnumerable<ParsedTraitRow> rows)
    {
        foreach (var row in rows)
        {
            yield return row;
        }

        await Task.CompletedTask;
    }

    private static decimal? ParsePositive(string? text)
    {
        return decimal.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands,
                   CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : null;
    }

    private static decimal? RoundPositive(decimal? value, Func<decimal, decimal> round)
    {
        if (value is null)
        {
            return null;
        }

        var rounded = round(value.Value);
        return rounded > 0 ? rounded : null;
    }

    private static string? Cell(string[] row, int index) => index < row.Length ? row[index] : null;

    private static string ExcelCell(IExcelDataReader reader, int index)
    {
        return index >= reader.FieldCount || reader.GetValue(index) is not { } value
            ? string.Empty
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static string? ArrayCell(Array values, int index)
    {
        return index >= values.Length || values.GetValue(index) is not { } value
            ? null
            : Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    private static string? ScientificName(string? genus, string? species)
    {
        return string.IsNullOrWhiteSpace(genus) || string.IsNullOrWhiteSpace(species)
            ? null
            : $"{genus} {species}";
    }

    private static string MapAnAgeOrigin(string? value)
    {
        if (value?.Contains("captiv", StringComparison.OrdinalIgnoreCase) == true)
        {
            return "captivity";
        }

        if (value?.Contains("wild", StringComparison.OrdinalIgnoreCase) == true)
        {
            return "wild";
        }

        return "unknown";
    }

    private static string? MapAmphiBioLengthKind(string? order)
    {
        if (IsOrder(order, "Anura"))
        {
            return "snout_vent";
        }

        return IsOrder(order, "Caudata") || IsOrder(order, "Gymnophiona") ? "total" : null;
    }

    private static string? MapAmphiBioActivity(string? diurnal, string? nocturnal, string? crepuscular)
    {
        var values = new[] { ParseBinary(diurnal), ParseBinary(nocturnal), ParseBinary(crepuscular) };
        if (values.Any(value => value is null) || values.Count(value => value == true) != 1)
        {
            return null;
        }

        return Array.IndexOf(values, true) switch
        {
            0 => "Diurnal",
            1 => "Nocturnal",
            _ => "Crepuscular"
        };
    }

    private static bool? ParseBinary(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (decimal.TryParse(value, NumberStyles.Float | NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture, out var number))
        {
            return number switch
            {
                0 => false,
                1 => true,
                _ => null
            };
        }

        return value?.Trim().ToLowerInvariant() switch
        {
            "true" or "yes" => true,
            "false" or "no" => false,
            _ => null
        };
    }

    private static string? MapClearActivity(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "diurnal" => "Diurnal",
            "nocturnal" => "Nocturnal",
            "crepuscular" => "Crepuscular",
            _ => null
        };
    }

    private static string? MapFishLengthKind(string? code)
    {
        return code?.Trim().ToUpperInvariant() switch
        {
            "TL" => "total",
            "SL" => "standard",
            "FL" => "fork",
            null or "" => null,
            _ => code.Trim().ToLowerInvariant()
        };
    }

    private static bool IsOrder(string? value, string expected)
    {
        return string.Equals(value?.Trim(), expected, StringComparison.OrdinalIgnoreCase);
    }

    private static DataField RequireField(IReadOnlyDictionary<string, DataField> fields, string name)
    {
        return fields.TryGetValue(name, out var field)
            ? field
            : throw new InvalidDataException($"Required parquet column '{name}' is missing.");
    }

    private static async Task<Array> ReadParquetColumnAsync(
        ParquetRowGroupReader rowGroup,
        DataField field)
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

    private sealed class ColumnMap
    {
        private readonly Dictionary<string, int> _columns;

        public ColumnMap(IReadOnlyList<string> headers)
        {
            _columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < headers.Count; index++)
            {
                var name = headers[index].Trim();
                if (!string.IsNullOrEmpty(name))
                {
                    _columns.TryAdd(name, index);
                }
            }
        }

        public int Require(string name)
        {
            return _columns.TryGetValue(name, out var index)
                ? index
                : throw new InvalidDataException($"Required column '{name}' is missing.");
        }

        public int RequireAny(params string[] names)
        {
            foreach (var name in names)
            {
                if (_columns.TryGetValue(name, out var index))
                {
                    return index;
                }
            }

            throw new InvalidDataException($"Required column '{string.Join("' or '", names)}' is missing.");
        }
    }
}