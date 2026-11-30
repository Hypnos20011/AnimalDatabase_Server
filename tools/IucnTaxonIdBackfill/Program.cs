using System.Text;
using System.Text.Json;
using AnimalDatabase.Api.Services;

string? inputPath = null;
string? sqlPath = null;
var checkUrls = false;

for (var index = 0; index < args.Length; index++)
{
    switch (args[index])
    {
        case "--input" when index + 1 < args.Length:
            inputPath = args[++index];
            break;
        case "--sql-out" when index + 1 < args.Length:
            sqlPath = args[++index];
            break;
        case "--check-urls":
            checkUrls = true;
            break;
        default:
            Console.Error.WriteLine("Usage: --input <animals.json> --sql-out <backfill.sql> [--check-urls]");
            return 2;
    }
}

if (inputPath is null || sqlPath is null)
{
    Console.Error.WriteLine("Usage: --input <animals.json> --sql-out <backfill.sql> [--check-urls]");
    return 2;
}

try
{
    var json = await File.ReadAllTextAsync(inputPath);
    var animals = JsonSerializer.Deserialize<List<IucnTaxonIdInput>>(json,
        new JsonSerializerOptions(JsonSerializerDefaults.Web))
                  ?? throw new InvalidDataException("The input JSON must be an array of animal rows.");
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    var lookup = new IucnTaxonIdLookup(http);
    var result = await lookup.GenerateAsync(animals, checkUrls);
    var fullSqlPath = Path.GetFullPath(sqlPath);
    var reportPath = Path.ChangeExtension(fullSqlPath, ".report.json");
    Directory.CreateDirectory(Path.GetDirectoryName(fullSqlPath)!);
    await File.WriteAllTextAsync(fullSqlPath, result.Sql, new UTF8Encoding(false));
    await File.WriteAllTextAsync(reportPath,
        JsonSerializer.Serialize(result.Report, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true
        }), new UTF8Encoding(false));
    var updateCount = result.Report.Count(item => item.Status == "updated");
    Console.WriteLine($"Wrote {result.Report.Count} report entries to {reportPath}.");
    Console.WriteLine($"Wrote {updateCount} SQL updates to {fullSqlPath}.");
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}