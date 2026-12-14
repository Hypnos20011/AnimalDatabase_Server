using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Tests;

public class TrustedDatasetMigrationTests
{
    [Fact]
    public void Migration_creates_only_the_two_idempotent_trusted_dataset_tables()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(root, "Database", "trusted_datasets.sql"));
        var schema = File.ReadAllText(Path.Combine(root, "deploy", "schema.sql"));

        Assert.Equal(2, Regex.Matches(migration, @"CREATE\s+TABLE\s+IF\s+NOT\s+EXISTS", RegexOptions.IgnoreCase).Count);
        Assert.Contains("CREATE TABLE IF NOT EXISTS `trait_dataset`", migration);
        Assert.Contains("CREATE TABLE IF NOT EXISTS `trait_dataset_species`", migration);
        Assert.Contains("PRIMARY KEY (`dataset_key`, `name_key`)", migration);
        Assert.Contains("INDEX `idx_trait_dataset_species_name_key` (`name_key`)", migration);
        Assert.Contains("COLLATE=utf8mb4_uca1400_ai_ci", migration);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(ALTER|DROP|INSERT|UPDATE|DELETE)\b"), migration);
        Assert.DoesNotContain("FOREIGN KEY", migration);
        Assert.Contains("CREATE TABLE IF NOT EXISTS `trait_dataset`", schema);
        Assert.Contains("CREATE TABLE IF NOT EXISTS `trait_dataset_species`", schema);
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