using TraitDatasetImporter;

namespace TraitDatasetImporter;

internal static class ImporterProgram
{
    private static async Task<int> Main(string[] args)
    {
        string? inputDir = null;
        string? outputDir = null;
        string? animalsJsonPath = null;
        string? onlyDatasetKey = null;
        string? rangeInputDir = null;

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--input-dir" when index + 1 < args.Length:
                    inputDir = args[++index];
                    break;
                case "--output-dir" when index + 1 < args.Length:
                    outputDir = args[++index];
                    break;
                case "--animals-json" when index + 1 < args.Length:
                    animalsJsonPath = args[++index];
                    break;
                case "--only" when index + 1 < args.Length:
                    onlyDatasetKey = args[++index];
                    break;
                case "--range-input-dir" when index + 1 < args.Length:
                    rangeInputDir = args[++index];
                    break;
                default:
                    Console.Error.WriteLine("Usage: --input-dir <folder> --output-dir <folder> [--animals-json <animals.json>] [--only <dataset_key>] [--range-input-dir <folder>]");
                    return 2;
            }
        }

        if (string.IsNullOrWhiteSpace(inputDir) || string.IsNullOrWhiteSpace(outputDir))
        {
            Console.Error.WriteLine("Usage: --input-dir <folder> --output-dir <folder> [--animals-json <animals.json>] [--only <dataset_key>] [--range-input-dir <folder>]");
            return 2;
        }

        try
        {
            return await ImportRunner.RunAsync(inputDir, outputDir, animalsJsonPath, onlyDatasetKey,
                writeLine: Console.WriteLine, writeError: Console.Error.WriteLine, rangeInputDir: rangeInputDir);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }
}